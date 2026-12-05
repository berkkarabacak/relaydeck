using System.Text.Json;

namespace RelayDeck.App;

internal enum TerminalMessageKind
{
    Ready,
    Input,
    Resize,
    Copy,
    Paste,
    Error,
}

internal sealed record TerminalBridgeMessage(
    TerminalMessageKind Kind,
    byte[]? Data = null,
    uint Columns = 0,
    uint Rows = 0,
    uint Width = 0,
    uint Height = 0);

internal static class TerminalBridgeProtocol
{
    internal const int MaximumMessageCharacters = 262144;
    internal const int MaximumDataBytes = 131072;

    public static bool TryParse(string json, Guid expectedSessionId, out TerminalBridgeMessage? message)
    {
        message = null;
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaximumMessageCharacters || expectedSessionId == Guid.Empty)
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("type", out var typeElement)
                || typeElement.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("sessionId", out var sessionElement)
                || !sessionElement.TryGetGuid(out var sessionId)
                || sessionId != expectedSessionId)
            {
                return false;
            }

            switch (typeElement.GetString())
            {
                case "ready":
                    message = new TerminalBridgeMessage(TerminalMessageKind.Ready);
                    return true;
                case "paste":
                    message = new TerminalBridgeMessage(TerminalMessageKind.Paste);
                    return true;
                case "error":
                    message = new TerminalBridgeMessage(TerminalMessageKind.Error);
                    return true;
                case "input":
                case "copy":
                    return TryReadData(root, typeElement.GetString() == "input"
                        ? TerminalMessageKind.Input
                        : TerminalMessageKind.Copy, out message);
                case "resize":
                    return TryReadResize(root, out message);
                default:
                    return false;
            }
        }
        catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    public static string CreateOutput(Guid sessionId, ReadOnlySpan<byte> data) => JsonSerializer.Serialize(new
    {
        type = "output",
        sessionId,
        data = Convert.ToBase64String(data),
    });

    public static string CreateFit(Guid sessionId) => JsonSerializer.Serialize(new { type = "fit", sessionId });

    private static bool TryReadData(
        JsonElement root,
        TerminalMessageKind kind,
        out TerminalBridgeMessage? message)
    {
        message = null;
        if (!root.TryGetProperty("data", out var dataElement) || dataElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var encoded = dataElement.GetString();
        if (encoded is null || encoded.Length > MaximumDataBytes * 4 / 3 + 4)
        {
            return false;
        }

        var data = Convert.FromBase64String(encoded);
        if (data.Length > MaximumDataBytes)
        {
            return false;
        }

        message = new TerminalBridgeMessage(kind, data);
        return true;
    }

    private static bool TryReadResize(JsonElement root, out TerminalBridgeMessage? message)
    {
        message = null;
        if (!root.TryGetProperty("columns", out var columns)
            || !root.TryGetProperty("rows", out var rows)
            || !root.TryGetProperty("width", out var width)
            || !root.TryGetProperty("height", out var height)
            || !columns.TryGetUInt32(out var columnCount)
            || !rows.TryGetUInt32(out var rowCount)
            || !width.TryGetUInt32(out var pixelWidth)
            || !height.TryGetUInt32(out var pixelHeight)
            || columnCount is 0 or > 1000
            || rowCount is 0 or > 1000
            || pixelWidth > 100000
            || pixelHeight > 100000)
        {
            return false;
        }

        message = new TerminalBridgeMessage(TerminalMessageKind.Resize, Columns: columnCount, Rows: rowCount, Width: pixelWidth, Height: pixelHeight);
        return true;
    }
}
