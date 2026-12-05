using System.Text;
using System.Text.Json;
using RelayDeck.App;

namespace RelayDeck.Integration.Tests;

public sealed class TerminalBridgeProtocolTests
{
    [Fact]
    public void InputAndOutput_PreserveUtf8BytesAndRequireSessionIdentity()
    {
        var sessionId = Guid.NewGuid();
        var inputBytes = Encoding.UTF8.GetBytes("echo こんにちは 🚀\n");
        var input = JsonSerializer.Serialize(new
        {
            type = "input",
            sessionId,
            data = Convert.ToBase64String(inputBytes),
        });

        Assert.True(TerminalBridgeProtocol.TryParse(input, sessionId, out var message));
        Assert.Equal(TerminalMessageKind.Input, message!.Kind);
        Assert.Equal(inputBytes, message.Data);
        Assert.False(TerminalBridgeProtocol.TryParse(input, Guid.NewGuid(), out _));

        var output = TerminalBridgeProtocol.CreateOutput(sessionId, inputBytes);
        using var document = JsonDocument.Parse(output);
        Assert.Equal(Convert.ToBase64String(inputBytes), document.RootElement.GetProperty("data").GetString());
        Assert.DoesNotContain("こんにちは", output, StringComparison.Ordinal);
    }

    [Fact]
    public void ControlMessages_ParseOnlyValidBoundedValues()
    {
        var sessionId = Guid.NewGuid();
        AssertMessage("""{"type":"ready"}""", sessionId, TerminalMessageKind.Ready);
        AssertMessage("""{"type":"paste"}""", sessionId, TerminalMessageKind.Paste);
        AssertMessage("""{"type":"error","code":"test"}""", sessionId, TerminalMessageKind.Error);

        var resize = JsonSerializer.Serialize(new { type = "resize", sessionId, columns = 120, rows = 40, width = 960, height = 640 });
        Assert.True(TerminalBridgeProtocol.TryParse(resize, sessionId, out var message));
        Assert.Equal(120u, message!.Columns);
        Assert.Equal(40u, message.Rows);
        Assert.Equal(960u, message.Width);
        Assert.Equal(640u, message.Height);
    }

    [Theory]
    [InlineData("{ malformed")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"type":"unknown"}""")]
    [InlineData("""{"type":"input","data":"%%%"}""")]
    [InlineData("""{"type":"input","data":42}""")]
    [InlineData("""{"type":"resize","columns":0,"rows":24,"width":0,"height":0}""")]
    [InlineData("""{"type":"resize","columns":"80","rows":24,"width":0,"height":0}""")]
    public void MalformedMessages_AreRejectedWithoutThrowing(string payload)
    {
        var sessionId = Guid.NewGuid();
        var json = payload.Contains('}', StringComparison.Ordinal)
            ? payload.Insert(payload.LastIndexOf('}'), $",\"sessionId\":\"{sessionId}\"")
            : payload;
        Assert.False(TerminalBridgeProtocol.TryParse(json, sessionId, out var message));
        Assert.Null(message);
    }

    [Fact]
    public void OversizedData_IsRejected()
    {
        var sessionId = Guid.NewGuid();
        var json = JsonSerializer.Serialize(new
        {
            type = "input",
            sessionId,
            data = Convert.ToBase64String(new byte[TerminalBridgeProtocol.MaximumDataBytes + 1]),
        });

        Assert.False(TerminalBridgeProtocol.TryParse(json, sessionId, out _));
    }

    private static void AssertMessage(string payload, Guid sessionId, TerminalMessageKind expected)
    {
        var json = payload.Insert(payload.LastIndexOf('}'), $",\"sessionId\":\"{sessionId}\"");
        Assert.True(TerminalBridgeProtocol.TryParse(json, sessionId, out var message));
        Assert.Equal(expected, message!.Kind);
    }
}

public sealed class TerminalAssetTests
{
    [Fact]
    public void RuntimeAssets_AreLocalPinnedAndLicensed()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Assets", "terminal");
        foreach (var name in new[] { "xterm.js", "xterm.css", "addon-fit.js", "terminal.html", "terminal.css", "terminal.js" })
        {
            var path = Path.Combine(root, name);
            Assert.True(File.Exists(path), $"Missing local terminal asset: {name}");
            Assert.True(new FileInfo(path).Length > 0);
        }

        var manifest = File.ReadAllText(Path.Combine(root, "assets.json"));
        Assert.Contains("\"version\": \"6.0.0\"", manifest, StringComparison.Ordinal);
        Assert.Contains("\"version\": \"0.11.0\"", manifest, StringComparison.Ordinal);
        Assert.Contains("sha512-", manifest, StringComparison.Ordinal);
        Assert.Contains("Permission is hereby granted", File.ReadAllText(Path.Combine(root, "LICENSE-xterm.txt")), StringComparison.Ordinal);
        Assert.Contains("Permission is hereby granted", File.ReadAllText(Path.Combine(root, "LICENSE-addon-fit.txt")), StringComparison.Ordinal);

        var html = File.ReadAllText(Path.Combine(root, "terminal.html"));
        var script = File.ReadAllText(Path.Combine(root, "terminal.js"));
        Assert.Contains("default-src 'self'", html, StringComparison.Ordinal);
        Assert.Contains("connect-src 'none'", html, StringComparison.Ordinal);
        Assert.DoesNotContain("fetch(", script, StringComparison.Ordinal);
        Assert.DoesNotContain("XMLHttpRequest", script, StringComparison.Ordinal);
        Assert.Contains("message.sessionId !== sessionId", script, StringComparison.Ordinal);
        Assert.Contains("event.preventDefault();", script, StringComparison.Ordinal);
        Assert.Contains("event.stopPropagation();", script, StringComparison.Ordinal);
        Assert.Contains("return consumeClipboardShortcut(event);", script, StringComparison.Ordinal);
    }
}
