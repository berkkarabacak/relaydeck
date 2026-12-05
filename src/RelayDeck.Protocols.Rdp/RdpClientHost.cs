using System.Runtime.InteropServices;
using System.Windows.Forms;
using RelayDeck.Core;

namespace RelayDeck.Protocols.Rdp;

public sealed record RdpConnectionSnapshot(bool IsConnected, int ExtendedDisconnectReason);
public sealed record RdpSecuritySnapshot(
    uint AuthenticationLevel,
    bool CredSspEnabled,
    bool ClipboardEnabled,
    bool DrivesEnabled,
    bool PrintersEnabled,
    bool PortsEnabled,
    bool SmartCardsEnabled);

/// <summary>
/// Hosts Microsoft's installed RDP ActiveX control without requiring generated interop binaries.
/// All members must be called from the owning STA/UI thread.
/// </summary>
public sealed class RdpClientHost : AxHost
{
    private const string RdpClientClsid = "4EB89FF4-7F78-4A0F-8B8D-2BF02E94E4B2";
    private object? _client;
    private bool _disposed;

    public RdpClientHost()
        : base(RdpClientClsid)
    {
    }

    public void Configure(ServerProfile profile, string? password)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (profile.Protocol != ConnectionProtocol.Rdp)
        {
            throw new ArgumentException("The profile must use RDP.", nameof(profile));
        }

        var errors = profile.Validate();
        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(Environment.NewLine, errors), nameof(profile));
        }

        try
        {
            dynamic client = GetClient();
            client.Server = profile.HostName.Trim();
            client.UserName = profile.Username.Trim();
            client.ColorDepth = 32;
            client.DesktopWidth = Math.Max(1024, Width);
            client.DesktopHeight = Math.Max(768, Height);

            client.AdvancedSettings2.RDPPort = profile.Port;
            client.AdvancedSettings4.AuthenticationLevel = 1U;
            client.AdvancedSettings5.EnableCredSspSupport = true;
            client.AdvancedSettings2.RedirectClipboard = true;

            client.AdvancedSettings5.RedirectDrives = profile.RedirectDrives;
            client.AdvancedSettings5.RedirectPrinters = false;
            client.AdvancedSettings5.RedirectPorts = false;
            client.AdvancedSettings5.RedirectSmartCards = false;

            if (password is not null)
            {
                client.ClearTextPassword = password;
            }
        }
        catch (Exception exception) when (exception is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or COMException)
        {
            throw new InvalidOperationException(
                "The installed Microsoft RDP ActiveX control does not support RelayDeck's required secure settings.",
                exception);
        }
    }

    public RdpSecuritySnapshot GetSecuritySnapshot()
    {
        dynamic client = GetClient();
        return new RdpSecuritySnapshot(
            Convert.ToUInt32(client.AdvancedSettings4.AuthenticationLevel),
            Convert.ToBoolean(client.AdvancedSettings5.EnableCredSspSupport),
            Convert.ToBoolean(client.AdvancedSettings2.RedirectClipboard),
            Convert.ToBoolean(client.AdvancedSettings5.RedirectDrives),
            Convert.ToBoolean(client.AdvancedSettings5.RedirectPrinters),
            Convert.ToBoolean(client.AdvancedSettings5.RedirectPorts),
            Convert.ToBoolean(client.AdvancedSettings5.RedirectSmartCards));
    }

    public RdpConnectionSnapshot GetConnectionSnapshot()
    {
        dynamic client = GetClient();
        var connected = Convert.ToInt32(client.Connected) != 0;
        return new RdpConnectionSnapshot(
            connected,
            connected ? 0 : Convert.ToInt32(client.ExtendedDisconnectReason));
    }

    public void Connect()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        dynamic client = GetClient();
        client.Connect();
    }

    public void Disconnect()
    {
        if (_disposed)
        {
            return;
        }

        dynamic client = GetClient();
        if (Convert.ToInt32(client.Connected) != 0)
        {
            client.Disconnect();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _client = null;
        }

        base.Dispose(disposing);
    }

    private object GetClient()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!IsHandleCreated)
        {
            CreateControl();
        }

        return _client ??= GetOcx()
            ?? throw new InvalidOperationException("The Microsoft RDP ActiveX control could not be initialized.");
    }
}
