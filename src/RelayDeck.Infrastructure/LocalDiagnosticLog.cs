using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using RelayDeck.Core;

namespace RelayDeck.Infrastructure;

/// <summary>A best-effort local log with bounded files and defense-in-depth redaction.</summary>
public sealed class LocalDiagnosticLog : ILocalDiagnostics
{
    internal const int MaximumLogBytes = 256 * 1024;
    private const int MaximumDetailCharacters = 2048;
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> FileGates =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly Regex PemBlock = new(
        @"-----BEGIN [^-]*PRIVATE KEY-----.*?-----END [^-]*PRIVATE KEY-----",
        RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex SecretAssignment = new(
        @"(?i)([\u0022']?\b(?:password|passphrase|token|secret|api[_-]?key|private[_-]?key)\b[\u0022']?\s*[:=]\s*)(?:\u0022[^\u0022\r\n]*\u0022|'[^'\r\n]*'|[^\s,;]+)",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex QuotedUserPath = new(
        @"\u0022(?:[A-Za-z]:\\|\\\\|/(?:home|Users)/)[^\u0022\r\n]*\u0022",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex AuthorizationValue = new(
        @"(?i)\b(?:Bearer|Basic)\s+[A-Za-z0-9+/=_.:-]+",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex WindowsPath = new(
        @"(?:[A-Za-z]:\\|\\\\)[^\s\u0022']+",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex UnixHomePath = new(
        @"/(?:home|Users)/[^\s\u0022']+",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private readonly string _logPath;
    private readonly SemaphoreSlim _gate;

    public LocalDiagnosticLog(RelayDeckDataPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _logPath = Path.Combine(paths.LogsDirectory, "relaydeck.log");
        _gate = FileGates.GetOrAdd(_logPath, _ => new SemaphoreSlim(1, 1));
    }

    public async Task WriteAsync(
        string eventName,
        string detail,
        CancellationToken cancellationToken = default)
    {
        var safeEvent = string.IsNullOrWhiteSpace(eventName)
            ? "unspecified"
            : new string(eventName.Where(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-').Take(80).ToArray());
        if (safeEvent.Length == 0)
        {
            safeEvent = "unspecified";
        }

        var safeDetail = Redact(detail ?? string.Empty);
        var line = $"{DateTimeOffset.UtcNow:O}\t{safeEvent}\t{safeDetail}{Environment.NewLine}";
        var bytes = Encoding.UTF8.GetBytes(line);
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
            if (File.Exists(_logPath) && new FileInfo(_logPath).Length + bytes.Length > MaximumLogBytes)
            {
                File.Move(_logPath, PreviousLogPath(_logPath), overwrite: true);
            }

            await using var stream = new FileStream(
                _logPath,
                FileMode.Append,
                FileAccess.Write,
                FileShare.Read,
                4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough);
            await stream.WriteAsync(bytes, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Diagnostics must never prevent a connection or a configuration save.
        }
        finally
        {
            _gate.Release();
        }
    }

    internal static string Redact(string detail)
    {
        var redacted = PemBlock.Replace(detail, "<private-key-redacted>");
        redacted = SecretAssignment.Replace(redacted, "$1<redacted>");
        redacted = AuthorizationValue.Replace(redacted, "<authorization-redacted>");
        redacted = QuotedUserPath.Replace(redacted, "\u0022<path>\u0022");
        redacted = WindowsPath.Replace(redacted, "<path>");
        redacted = UnixHomePath.Replace(redacted, "<path>");
        redacted = redacted.Replace('\r', ' ').Replace('\n', ' ');
        return redacted.Length <= MaximumDetailCharacters
            ? redacted
            : redacted[..MaximumDetailCharacters] + " <truncated>";
    }

    private static string PreviousLogPath(string path) => Path.Combine(
        Path.GetDirectoryName(path)!,
        "relaydeck.previous.log");
}
