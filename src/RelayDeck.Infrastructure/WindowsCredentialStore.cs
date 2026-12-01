using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using RelayDeck.Core;

namespace RelayDeck.Infrastructure;

public sealed class WindowsCredentialStore : ICredentialStore
{
    private const uint CredentialTypeGeneric = 1;
    private const uint CredentialPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;
    private const int MaximumCredentialBlobBytes = 2560;

    public string? Read(CredentialReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);

        if (!CredRead(reference.Value, CredentialTypeGeneric, 0, out var credentialPointer))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == ErrorNotFound)
            {
                return null;
            }

            throw new InvalidOperationException(
                "Windows Credential Manager could not read the credential.",
                new Win32Exception(error));
        }

        byte[]? bytes = null;
        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(credentialPointer);
            if (credential.CredentialBlobSize > int.MaxValue)
            {
                throw new InvalidDataException("The stored credential is too large to read.");
            }

            if (credential.CredentialBlobSize == 0 || credential.CredentialBlob == IntPtr.Zero)
            {
                return null;
            }

            bytes = new byte[(int)credential.CredentialBlobSize];
            Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length);
            return Encoding.Unicode.GetString(bytes);
        }
        finally
        {
            if (bytes is not null)
            {
                CryptographicOperations.ZeroMemory(bytes);
            }

            CredFree(credentialPointer);
        }
    }

    public void Save(CredentialReference reference, string secret)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(secret);
        if (secret.Length == 0)
        {
            throw new ArgumentException("An empty credential cannot be stored.", nameof(secret));
        }

        var bytes = Encoding.Unicode.GetBytes(secret);
        if (bytes.Length > MaximumCredentialBlobBytes)
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw new ArgumentException("The credential exceeds the Windows Credential Manager size limit.", nameof(secret));
        }

        var handle = IntPtr.Zero;
        try
        {
            handle = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, handle, bytes.Length);

            var credential = new NativeCredential
            {
                Type = CredentialTypeGeneric,
                TargetName = reference.Value,
                CredentialBlob = handle,
                CredentialBlobSize = (uint)bytes.Length,
                Persist = CredentialPersistLocalMachine,
                UserName = "RelayDeck",
            };

            if (!CredWrite(ref credential, 0))
            {
                var error = Marshal.GetLastWin32Error();
                throw new InvalidOperationException(
                    "Windows Credential Manager could not save the credential.",
                    new Win32Exception(error));
            }
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                var buffer = new byte[bytes.Length];
                Marshal.Copy(handle, buffer, 0, buffer.Length);
                CryptographicOperations.ZeroMemory(buffer);
                Marshal.Copy(buffer, 0, handle, buffer.Length);
                Marshal.FreeHGlobal(handle);
            }

            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public void Delete(CredentialReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (CredDelete(reference.Value, CredentialTypeGeneric, 0))
        {
            return;
        }

        var error = Marshal.GetLastWin32Error();
        if (error != ErrorNotFound)
        {
            throw new InvalidOperationException(
                "Windows Credential Manager could not delete the credential.",
                new Win32Exception(error));
        }
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string targetName, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string targetName, uint type, uint flags);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern void CredFree(IntPtr credential);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        internal uint Flags;
        internal uint Type;
        internal string? TargetName;
        internal string? Comment;
        internal System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        internal uint CredentialBlobSize;
        internal IntPtr CredentialBlob;
        internal uint Persist;
        internal uint AttributeCount;
        internal IntPtr Attributes;
        internal string? TargetAlias;
        internal string? UserName;
    }
}
