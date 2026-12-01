namespace RelayDeck.Integration.Tests;

internal sealed class TemporaryDirectory : IDisposable
{
    internal TemporaryDirectory()
    {
        Root = Path.Combine(Path.GetTempPath(), "RelayDeck.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    internal string Root { get; }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (IOException)
        {
            // Test cleanup is best-effort; test results already report the primary failure.
        }
        catch (UnauthorizedAccessException)
        {
            // Test cleanup is best-effort; test results already report the primary failure.
        }
    }
}
