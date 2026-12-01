using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RelayDeck.Infrastructure;

internal sealed class VersionedJsonFile
{
    internal const int CurrentSchemaVersion = 1;

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> FileGates =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions SerializerOptions = CreateSerializerOptions();

    private readonly string _path;
    private readonly SemaphoreSlim _gate;

    internal VersionedJsonFile(string path)
    {
        _path = Path.GetFullPath(path);
        _gate = FileGates.GetOrAdd(_path, _ => new SemaphoreSlim(1, 1));
    }

    internal async Task<T?> LoadAsync<T>(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_path))
            {
                return default;
            }

            try
            {
                await using var stream = new FileStream(
                    _path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    4096,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);

                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                var root = document.RootElement;

                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("schemaVersion", out var versionElement)
                    || !versionElement.TryGetInt32(out var version))
                {
                    throw new InvalidDataException("The RelayDeck file has no valid schema version.");
                }

                if (version != CurrentSchemaVersion)
                {
                    throw new InvalidDataException(
                        $"RelayDeck schema version {version} is not supported by this application version.");
                }

                if (!root.TryGetProperty("data", out var dataElement)
                    || dataElement.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                {
                    throw new InvalidDataException("The RelayDeck file has no data payload.");
                }

                var value = dataElement.Deserialize<T>(SerializerOptions)
                    ?? throw new InvalidDataException("The RelayDeck data payload is empty.");
                return value;
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException("The RelayDeck file is malformed. It was left unchanged.", exception);
            }
            catch (NotSupportedException exception)
            {
                throw new InvalidDataException("The RelayDeck file contains unsupported data. It was left unchanged.", exception);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    internal async Task SaveAsync<T>(T value, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(value);

        var json = JsonSerializer.Serialize(
            new StoreEnvelope<T>(CurrentSchemaVersion, value),
            SerializerOptions);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var temporaryPath = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(json), cancellationToken)
                    .ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            await RetryTransientIoAsync(
                cancellation =>
                {
                    if (File.Exists(_path))
                    {
                        File.Replace(temporaryPath, _path, null);
                    }
                    else
                    {
                        File.Move(temporaryPath, _path);
                    }

                    return Task.CompletedTask;
                },
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }

            _gate.Release();
        }
    }

    internal static async Task RetryTransientIoAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken)
    {
        const int maximumAttempts = 5;
        ArgumentNullException.ThrowIfNull(operation);

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await operation(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (IOException) when (attempt < maximumAttempts)
            {
                var delay = TimeSpan.FromMilliseconds(50 * (1 << (attempt - 1)));
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static JsonSerializerOptions CreateSerializerOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false,
            WriteIndented = true,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed record StoreEnvelope<T>(int SchemaVersion, T Data);
}
