using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsWebView
{
    private ulong? _latestNavigation;
    private bool _isLoading;
    private WebViewException? _navigationError;

    private Result<WebViewException> Configure(WebViewOptions options)
    {
        int status = ConfigureSettings(options);
        if (status < 0) { return new(Failure("Configure WebView2", status)); }
        status = FilterResources();
        if (status < 0) { return new(Failure("Configure local WebView resources", status)); }
        return RegisterWebViewEvents();
    }

    private int ConfigureSettings(WebViewOptions options)
    {
        int status = WebView2Abi.ReadPointer(_web, 3, out nint settings);
        if (status < 0) { return status; }
        try
        {
            status = WebView2Abi.Call(settings, 6, 0);
            if (status >= 0) { status = WebView2Abi.Call(settings, 8, 0); }
            if (status < 0 || options.AllowPageDrops) { return status; }
            status = WindowsCom.Query(_controller, WebView2Abi.Controller4, out nint extended);
            if (status < 0) { return status; }
            try { return WebView2Abi.Call(extended, 37, 0); }
            finally { WindowsCom.Release(extended); }
        }
        finally { WindowsCom.Release(settings); }
    }

    private Result<WebViewException> RegisterWebViewEvents()
    {
        var events = new (nint Owner, int Slot, Guid Interface, Func<nint, nint, int> Callback)[]
        {
            (_web, 7, WebView2Abi.NavigationStarting, (_, args) => NavigationStarting(args)),
            (_web, 11, WebView2Abi.SourceChanged, (_, _) => UpdateNavigation()),
            (_web, 13, WebView2Abi.HistoryChanged, (_, _) => UpdateNavigation()),
            (_web, 15, WebView2Abi.NavigationCompleted, (_, args) => NavigationCompleted(args)),
            (_web, 21, WebView2Abi.DialogOpening, (_, args) => OnDialog(args)),
            (_web, 25, WebView2Abi.ProcessFailed, (_, args) => ProcessFailed(args)),
            (_web, 44, WebView2Abi.NewWindowRequested, (_, args) => OnNewWindow(args)),
            (_web, 46, WebView2Abi.TitleChanged, (_, _) => UpdateNavigation()),
            (_web, 55, new Guid("ab00b74c-15f1-4646-80e8-e76341d25d71"), (_, args) => OnResource(args)),
            (_controller, 13, WebView2Abi.MoveFocusRequested, (_, args) => MoveFocusRequested(args)),
            (_controller, 15, WebView2Abi.FocusChanged, (_, _) => ReportFocus(entered: true)),
            (_controller, 17, WebView2Abi.FocusChanged, (_, _) => ReportFocus(entered: false)),
            (_controller, 19, WebView2Abi.AcceleratorKeyPressed, (_, args) => AcceleratorKey(args)),
        };
        foreach (var entry in events)
        {
            using var callback = new WebViewComHandler(entry.Interface, entry.Callback, ReportInteropFailure);
            int status = WebView2Abi.AddHandler(entry.Owner, entry.Slot, callback.Address, out long token);
            if (status < 0) { return new(Failure("Subscribe to WebView2", status)); }
            _registrations.Add(new(entry.Owner, entry.Slot + 1, token));
        }
        return default;
    }

    public ValueTask<Result<WebViewException>> RunAsync(WebViewCommand command, CancellationToken cancellationToken)
    {
        if (_closed || cancellationToken.IsCancellationRequested) { return new(new Result<WebViewException>(Cancelled())); }
        int status = (command.Kind, command.Address, command.Html) switch
        {
            (WebViewCommandKind.Navigate, { } address, _) => WebView2Abi.CallText(_web, 5, address.AbsoluteUri),
            (WebViewCommandKind.LoadHtml, _, { } html) => WebView2Abi.CallText(_web, 6, html),
            (WebViewCommandKind.Back, _, _) => WebView2Abi.Call(_web, 40),
            (WebViewCommandKind.Forward, _, _) => WebView2Abi.Call(_web, 41),
            (WebViewCommandKind.Reload, _, _) => WebView2Abi.Call(_web, 31),
            _ => throw new InvalidOperationException("The WebView command has no matching arguments."),
        };
        return new(status < 0 ? new Result<WebViewException>(Failure("Submit navigation", status)) : default);
    }

    private int NavigationStarting(nint args)
    {
        if (_closed) { return WebView2Abi.Call(args, 8, 1); }
        ulong id = WebView2Abi.ReadId(args, 9);
        if (Uri.TryCreate(WebView2Abi.ReadString(args, 3), UriKind.Absolute, out var address) &&
            !_site.AllowNavigation(address, _lifetime.Token))
        {
            int status = WebView2Abi.Call(args, 8, 1);
            if (!_closed && status >= 0)
            {
                var refusal = new WebViewException(WebViewFailure.NavigationRefused, "The application refused this navigation.")
                {
                    NavigationAddress = address,
                };
                if (id == _latestNavigation || !_isLoading)
                {
                    _latestNavigation = null;
                    _isLoading = false;
                    _navigationError = refusal;
                }
                UpdateNavigation(refusal);
            }
            return status;
        }
        CancelDocumentRequests();
        _latestNavigation = id;
        _isLoading = true;
        _navigationError = null;
        return UpdateNavigation();
    }

    private int NavigationCompleted(nint args)
    {
        if (WebView2Abi.ReadId(args, 5) != _latestNavigation) { return 0; }
        _latestNavigation = null;
        _isLoading = false;
        if (WebView2Abi.ReadInt(args, 3) == 0 && _navigationError is null)
        {
            int status = WebView2Abi.ReadInt(args, 4);
            _navigationError = new(WebViewFailure.ProviderFailure, $"The page failed to load (WebView2 error {status}).");
        }
        return UpdateNavigation();
    }

    private int UpdateNavigation(WebViewException? failure = null)
    {
        if (_closed) { return 0; }
        _ = Uri.TryCreate(WebView2Abi.ReadString(_web, 4), UriKind.Absolute, out var address);
        bool back = WebView2Abi.ReadInt(_web, 38) != 0;
        bool forward = WebView2Abi.ReadInt(_web, 39) != 0;
        string? title = WebView2Abi.ReadString(_web, 48);
        var snapshot = new WebViewNavigation(address, _isLoading, back, forward, title, failure ?? _navigationError);
        _site.Application.Posts.Post(new PostedWork(() => { if (!_closed) { _site.PublishNavigation(snapshot); } }));
        return 0;
    }

    private int ProcessFailed(nint args)
    {
        int status = WebView2Abi.ReadInt(args, 3, out int kind);
        if (status < 0 || _closed) { return status; }
        switch (kind)
        {
            case 0: // Browser process exit closes the native controller.
                _site.Application.Posts.Post(new PostedWork(() =>
                {
                    if (!_closed) { _site.PublishFailure(new(WebViewFailure.ProviderFailure, "The WebView2 browser process stopped.")); }
                }));
                break;
            case 1: // The main frame can recover by reloading.
                _latestNavigation = null;
                _isLoading = false;
                _navigationError = new(WebViewFailure.ProviderFailure, "The page renderer stopped. Reload to recover.");
                return UpdateNavigation();
            case 2: // Keep the page available while the renderer may recover.
                return UpdateNavigation(new(WebViewFailure.ProviderFailure, "The page renderer is not responding."));
            case 3: // The parent document remains live when a subframe exits.
                return UpdateNavigation(new(WebViewFailure.ProviderFailure, "A frame in the page stopped rendering."));
        }
        return 0;
    }

    private int ReportFocus(bool entered)
    {
        if (_closed) { return 0; }
        if (entered) { _site.FocusEntered(_placement.Attachment); }
        else { _site.FocusLeft(_placement.Attachment); }
        return 0;
    }

    private int MoveFocusRequested(nint args)
    {
        var direction = (WebViewFocusDirection)WebView2Abi.ReadInt(args, 3);
        return _site.MoveFocusOutside(_placement.Attachment, direction) ? WebView2Abi.Call(args, 5, 1) : 0;
    }

    private int AcceleratorKey(nint args)
    {
        int kind = WebView2Abi.ReadInt(args, 3);
        if (kind is not (0 or 2)) { return 0; }
        uint bits = unchecked((uint)WebView2Abi.ReadInt(args, 5));
        var key = WindowsKeys.Logical(unchecked((uint)WebView2Abi.ReadInt(args, 4)), bits);
        return _site.TryReservedShortcut(_placement.Attachment, key, WindowsKeys.Modifiers(), (bits & 0x40000000) != 0)
            ? WebView2Abi.Call(args, 8, 1) : 0;
    }

    public async ValueTask<Result<string?, WebViewException>> ExecuteScriptAsync(string source, CancellationToken cancellationToken)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        if (_closed || cancellation.IsCancellationRequested) { return new(Cancelled()); }
        var completion = new TaskCompletionSource<Result<string?, WebViewException>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var callback = new WebViewComHandler(WebView2Abi.ScriptCompleted, (raw, value) =>
        {
            int status = unchecked((int)raw);
            completion.TrySetResult(status < 0 ? new(Failure("Execute script", status)) : new(Marshal.PtrToStringUni(value)));
            return 0;
        }, ReportInteropFailure);
        using var registration = cancellation.Token.Register(() => completion.TrySetResult(new(Cancelled())));
        int admitted = ExecuteScript(_web, source, callback.Address);
        if (admitted < 0) { completion.TrySetResult(new(Failure("Submit script", admitted))); }
        return await completion.Task;
    }

    private static unsafe int ExecuteScript(nint web, string source, nint callback)
    {
        fixed (char* text = source) { return WebView2Abi.Call(web, 29, (nint)text, callback); }
    }
}
