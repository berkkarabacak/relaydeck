using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using RelayDeck.Core;
using RelayDeck.Infrastructure;
using RelayDeck.Protocols.Ssh;

namespace RelayDeck.App;

public sealed partial class TerminalView : UserControl, IAsyncDisposable
{
    private const string VirtualHost = "relaydeck.terminal";
    private const int MaximumPendingBytes = 4 * 1024 * 1024;

    private readonly SshSession _session;
    private readonly string _assetDirectory;
    private readonly string _userDataDirectory;
    private readonly string _terminalUri;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Queue<byte[]> _pendingOutput = new();
    private readonly object _initializationSync = new();
    private readonly object _disposeSync = new();
    private Task? _initialization;
    private Task? _disposeTask;
    private int _pendingBytes;
    private bool _coreEventsAttached;
    private volatile bool _disposeRequested;

    public TerminalView(SshSession session, RelayDeckDataPaths paths)
        : this(
            session,
            Path.Combine(paths?.RootDirectory ?? throw new ArgumentNullException(nameof(paths)), "WebView2"),
            Path.Combine(AppContext.BaseDirectory, "Assets", "terminal"))
    {
    }

    internal TerminalView(SshSession session, string userDataDirectory, string assetDirectory)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _userDataDirectory = Path.GetFullPath(userDataDirectory);
        _assetDirectory = Path.GetFullPath(assetDirectory);
        _terminalUri = $"https://{VirtualHost}/terminal.html?session={session.Descriptor.SessionId:D}";
        InitializeComponent();
        _session.OutputReceived += Session_OutputReceived;
        _session.StateChanged += Session_StateChanged;
        Loaded += TerminalView_Loaded;
    }

    public event EventHandler<string>? ErrorOccurred;
    public bool IsReady => _ready.Task.IsCompletedSuccessfully;

    public Task EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposeRequested, this);
        lock (_initializationSync)
        {
            if (_initialization?.IsFaulted == true || _initialization?.IsCanceled == true)
            {
                _initialization = null;
            }

            _initialization ??= InitializeCoreAsync();
            return _initialization.WaitAsync(cancellationToken);
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeSync)
        {
            if (_disposeTask is null)
            {
                _disposeRequested = true;
                _disposeTask = DisposeCoreAsync();
            }

            return new ValueTask(_disposeTask);
        }
    }

    private async Task InitializeCoreAsync()
    {
        try
        {
            if (!File.Exists(Path.Combine(_assetDirectory, "terminal.html")))
            {
                throw new FileNotFoundException("The local terminal assets are missing.");
            }

            var environment = await CoreWebView2Environment.CreateAsync(null, _userDataDirectory);
            await Browser.EnsureCoreWebView2Async(environment);
            var core = Browser.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping(
                VirtualHost,
                _assetDirectory,
                CoreWebView2HostResourceAccessKind.Deny);
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsBuiltInErrorPageEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsPinchZoomEnabled = false;
            core.Settings.IsSwipeNavigationEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            if (!_coreEventsAttached)
            {
                core.WebMessageReceived += Core_WebMessageReceived;
                core.NavigationStarting += Core_NavigationStarting;
                core.NewWindowRequested += Core_NewWindowRequested;
                core.NavigationCompleted += Core_NavigationCompleted;
                _coreEventsAttached = true;
            }

            core.Navigate(_terminalUri);
            await _ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ReportError("The terminal could not initialize. Verify that WebView2 Runtime and the local terminal assets are available, then retry.");
            throw new InvalidOperationException("The local terminal could not initialize.");
        }
    }

    private async void TerminalView_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await EnsureInitializedAsync();
        }
        catch (Exception)
        {
            // The visible, sanitized error event has already been raised.
        }
    }

    private void Core_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (_disposeRequested)
        {
            return;
        }

        TerminalBridgeMessage? message;
        try
        {
            if (!TerminalBridgeProtocol.TryParse(args.WebMessageAsJson, _session.Descriptor.SessionId, out message)
                || message is null)
            {
                return;
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            return;
        }

        if (message.Kind == TerminalMessageKind.Ready)
        {
            _ready.TrySetResult();
            FlushPendingOutput();
            RequestFit();
            return;
        }

        if (message.Kind == TerminalMessageKind.Error)
        {
            ReportError("The terminal renderer reported an error. Reconnect or close and retry this terminal.");
            return;
        }

        _ = HandleMessageAsync(message);
    }

    private async Task HandleMessageAsync(TerminalBridgeMessage message)
    {
        try
        {
            switch (message.Kind)
            {
                case TerminalMessageKind.Input when message.Data is not null:
                    await _session.WriteAsync(message.Data);
                    break;
                case TerminalMessageKind.Resize:
                    await _session.ResizeAsync(message.Columns, message.Rows, message.Width, message.Height);
                    break;
                case TerminalMessageKind.Copy when message.Data is not null:
                    var text = Encoding.UTF8.GetString(message.Data);
                    if (text.Length > 0)
                    {
                        Clipboard.SetText(text);
                    }

                    break;
                case TerminalMessageKind.Paste:
                    if (Clipboard.ContainsText())
                    {
                        var pasted = Clipboard.GetText();
                        await _session.WriteAsync(Encoding.UTF8.GetBytes(pasted));
                    }

                    break;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is InvalidOperationException or ExternalException)
        {
            ReportError("The terminal input, resize, or clipboard action could not be completed. Reconnect and retry.");
        }
    }

    private void Session_OutputReceived(object? sender, SshOutputEventArgs args)
    {
        if (args.SessionId != _session.Descriptor.SessionId || _disposeRequested)
        {
            return;
        }

        _ = Dispatcher.BeginInvoke(new Action(() => QueueOrSendOutput(args.Data)));
    }

    private void Session_StateChanged(object? sender, SessionStateChangedEventArgs args)
    {
        if (args.Snapshot.State == SessionState.Connected)
        {
            _ = Dispatcher.BeginInvoke(new Action(RequestFit));
        }
    }

    private void QueueOrSendOutput(ReadOnlyMemory<byte> data)
    {
        if (_disposeRequested)
        {
            return;
        }

        if (_ready.Task.IsCompletedSuccessfully)
        {
            SendOutput(data);
            return;
        }

        var copy = data.ToArray();
        _pendingOutput.Enqueue(copy);
        _pendingBytes += copy.Length;
        while (_pendingBytes > MaximumPendingBytes && _pendingOutput.Count > 0)
        {
            _pendingBytes -= _pendingOutput.Dequeue().Length;
        }
    }

    private void FlushPendingOutput()
    {
        while (!_disposeRequested && _pendingOutput.Count > 0)
        {
            var next = _pendingOutput.Dequeue();
            _pendingBytes -= next.Length;
            SendOutput(next);
        }
    }

    private void SendOutput(ReadOnlyMemory<byte> data)
    {
        if (_disposeRequested || Browser.CoreWebView2 is null)
        {
            return;
        }

        try
        {
            Browser.CoreWebView2.PostWebMessageAsJson(
                TerminalBridgeProtocol.CreateOutput(_session.Descriptor.SessionId, data.Span));
        }
        catch (InvalidOperationException)
        {
            ReportError("The terminal output channel is unavailable. Reconnect or close and retry this terminal.");
        }
    }

    private void RequestFit()
    {
        if (_disposeRequested || !_ready.Task.IsCompletedSuccessfully || Browser.CoreWebView2 is null)
        {
            return;
        }

        try
        {
            Browser.CoreWebView2.PostWebMessageAsJson(TerminalBridgeProtocol.CreateFit(_session.Descriptor.SessionId));
        }
        catch (InvalidOperationException)
        {
            ReportError("The terminal resize channel is unavailable. Reconnect and retry.");
        }
    }

    private void Core_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (!string.Equals(args.Uri, _terminalUri, StringComparison.OrdinalIgnoreCase))
        {
            args.Cancel = true;
        }
    }

    private void Core_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs args) => args.Handled = true;

    private void Core_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess)
        {
            ReportError("The local terminal page could not be loaded. Check the application assets and retry.");
        }
    }

    private void ReportError(string diagnostic)
    {
        if (_disposeRequested)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(new Action(() => ReportError(diagnostic)));
            return;
        }

        ErrorOccurred?.Invoke(this, diagnostic);
    }

    private Task DisposeCoreAsync()
    {
        if (!Dispatcher.CheckAccess())
        {
            return Dispatcher.InvokeAsync(DisposeOnUiThread).Task;
        }

        DisposeOnUiThread();
        return Task.CompletedTask;
    }

    private void DisposeOnUiThread()
    {
        _session.OutputReceived -= Session_OutputReceived;
        _session.StateChanged -= Session_StateChanged;
        Loaded -= TerminalView_Loaded;
        if (Browser.CoreWebView2 is not null && _coreEventsAttached)
        {
            Browser.CoreWebView2.WebMessageReceived -= Core_WebMessageReceived;
            Browser.CoreWebView2.NavigationStarting -= Core_NavigationStarting;
            Browser.CoreWebView2.NewWindowRequested -= Core_NewWindowRequested;
            Browser.CoreWebView2.NavigationCompleted -= Core_NavigationCompleted;
            _coreEventsAttached = false;
        }

        _pendingOutput.Clear();
        _pendingBytes = 0;
        Browser.Dispose();
    }
}
