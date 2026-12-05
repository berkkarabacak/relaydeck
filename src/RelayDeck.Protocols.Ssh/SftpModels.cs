namespace RelayDeck.Protocols.Ssh;

/// <summary>A file or directory returned by an SFTP directory listing.</summary>
public sealed record SftpEntry(string Name, string FullName, bool IsDirectory, long Length);

/// <summary>Progress for one SFTP transfer. A null total means that the size is unknown.</summary>
public sealed record SftpTransferProgress(long TransferredBytes, long? TotalBytes)
{
    public long TransferredBytes { get; } = TransferredBytes >= 0
        ? TransferredBytes
        : throw new ArgumentOutOfRangeException(nameof(TransferredBytes));

    public long? TotalBytes { get; } = TotalBytes is null or >= 0
        ? TotalBytes
        : throw new ArgumentOutOfRangeException(nameof(TotalBytes));
}

/// <summary>POSIX-only remote paths. Windows path syntax is deliberately not accepted.</summary>
public static class SftpRemotePath
{
    public static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Enter a rooted POSIX remote path, such as /home/user.", nameof(path));
        }

        if (path[0] != '/' || path.Contains('\0')
            || path.Contains('\\'))
        {
            throw new ArgumentException("Remote paths must start with / and use POSIX forward slashes.", nameof(path));
        }

        var segments = new List<string>();
        foreach (var segment in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            switch (segment)
            {
                case ".":
                    continue;
                case "..":
                    if (segments.Count > 0)
                    {
                        segments.RemoveAt(segments.Count - 1);
                    }
                    continue;
                default:
                    segments.Add(segment);
                    continue;
            }
        }

        return segments.Count == 0 ? "/" : "/" + string.Join('/', segments);
    }

    public static string Combine(string directoryPath, string name)
    {
        var directory = Normalize(directoryPath);
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".."
            || name.Contains('/', StringComparison.Ordinal)
            || name.Contains('\\', StringComparison.Ordinal)
            || name.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("Choose a single valid remote file name.", nameof(name));
        }

        return Normalize(directory == "/" ? "/" + name : directory + "/" + name);
    }

    public static string GetParent(string path)
    {
        var normalized = Normalize(path);
        if (normalized == "/")
        {
            return "/";
        }

        var separator = normalized.LastIndexOf('/');
        return separator <= 0 ? "/" : normalized[..separator];
    }
}

internal sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
