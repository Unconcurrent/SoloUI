using System.Runtime.ExceptionServices;

namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsWebView : IWebViewSession
{
    private const int _runtimeMissing = unchecked((int)0x80070002);
    private readonly IWebViewSite _site;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<Registration> _registrations = [];
    private nint _parent;
    private nint _clipWindow;
    private nint _environment;
    private nint _controller;
    private nint _web;
    private WebViewPlacement _pending;
    private WebViewPlacement _placement;
    private bool _closed;

    private WindowsWebView(IWebViewSite site, nint parent)
    {
        _site = site;
        _parent = parent;
    }

    public bool OwnsNativeInput => true;

    internal static async ValueTask<Result<IWebViewSession, WebViewException>> OpenAsync(
        WindowsSurface owner, IWebViewSite site, WebViewOptions options, CancellationToken token)
    {
        var session = new WindowsWebView(site, owner.Handle);
        try
        {
            session._clipWindow = CreateClipWindow(owner.Handle);
            if (session._clipWindow == 0) { return session.Refuse("Could not create a child window for WebView2."); }
            var environment = await session.OpenEnvironmentAsync(token);
            if (!environment.IsSuccess) { return session.Refuse(environment.Error); }
            session._environment = environment.Value;
            var controller = await session.OpenControllerAsync(options.DataMode, token);
            if (!controller.IsSuccess) { return session.Refuse(controller.Error); }
            session._controller = controller.Value;
            if (token.IsCancellationRequested) { return session.Refuse(Cancelled()); }

            int status = WebView2Abi.ReadPointer(session._controller, 25, out session._web);
            if (status < 0 || session._web == 0) { return session.Refuse("WebView2 did not provide its document surface."); }
            var setup = session.Configure(options);
            return setup.IsSuccess ? new(session) : session.Refuse(setup.Error);
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return session.Refuse(Unavailable());
        }
        catch (OperationCanceledException)
        {
            return session.Refuse(Cancelled());
        }
    }

    private ValueTask<Result<nint, WebViewException>> OpenEnvironmentAsync(CancellationToken token)
    {
        string local = Environment.GetEnvironmentVariable("LOCALAPPDATA") ??
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string app = Path.GetFileNameWithoutExtension(AppDomain.CurrentDomain.FriendlyName);
        string profile = Path.Combine(local, "SoloUI", app, "WebView2");
        return OpenInterfaceAsync(WebView2Abi.EnvironmentCompleted,
            handler => WebView2Abi.CreateCoreWebView2EnvironmentWithOptions(null, profile, 0, handler),
            controller: false, token);
    }

    private ValueTask<Result<nint, WebViewException>> OpenControllerAsync(WebViewDataMode mode, CancellationToken token)
    {
        if (mode == WebViewDataMode.Persistent)
        {
            return OpenInterfaceAsync(WebView2Abi.ControllerCompleted,
                handler => WebView2Abi.Call(_environment, 3, _clipWindow, handler), controller: true, token);
        }
        return OpenPrivateControllerAsync(token);
    }

    private async ValueTask<Result<nint, WebViewException>> OpenPrivateControllerAsync(CancellationToken token)
    {
        if (WindowsCom.Query(_environment, WebView2Abi.Environment10, out nint modern) < 0)
        {
            return new(new WebViewException(WebViewFailure.EngineUnavailable, "Install a WebView2 runtime with private profiles."));
        }
        nint options = 0;
        try
        {
            int status = WebView2Abi.ReadPointer(modern, 20, out options);
            if (status >= 0) { status = WebView2Abi.Call(options, 6, 1); }
            if (status < 0) { return new(Failure("Configure a private profile", status)); }
            return await OpenInterfaceAsync(WebView2Abi.ControllerCompleted,
                handler => WebView2Abi.Call(modern, 21, _clipWindow, options, handler), controller: true, token);
        }
        finally
        {
            WindowsCom.Release(options);
            WindowsCom.Release(modern);
        }
    }

    private async ValueTask<Result<nint, WebViewException>> OpenInterfaceAsync(
        Guid iid, Func<nint, int> start, bool controller, CancellationToken token)
    {
        if (token.IsCancellationRequested) { return new(Cancelled()); }
        var completion = new TaskCompletionSource<Result<nint, WebViewException>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var callback = new WebViewComHandler(iid, (raw, instance) =>
        {
            int status = unchecked((int)raw);
            if (status < 0 || instance == 0)
            {
                string step = controller ? "Open WebView2 controller" : "Open WebView2 environment";
                completion.TrySetResult(new(status == _runtimeMissing ? Unavailable() : Failure(step, status)));
                return 0;
            }
            WebView2Abi.AddRef(instance);
            if (!completion.TrySetResult(new(instance)))
            {
                if (controller) { _ = WebView2Abi.Call(instance, 24); }
                WindowsCom.Release(instance);
            }
            return 0;
        }, ReportInteropFailure);
        using var registration = token.Register(() => completion.TrySetResult(new(Cancelled())));
        int admitted = start(callback.Address);
        if (admitted < 0)
        {
            completion.TrySetResult(new(admitted == _runtimeMissing ? Unavailable() : Failure("Start WebView2", admitted)));
        }
        return await completion.Task;
    }

    public Result<WebViewException> SetHost(IPlatformSurface? surface)
    {
        if (surface is not null && surface is not WindowsSurface)
        {
            return new(new WebViewException(WebViewFailure.EngineUnavailable, "This host cannot receive the Windows WebView."));
        }
        nint parent = (surface as WindowsSurface)?.Handle ?? 0;
        if (parent == _parent) { return default; }
        _ = ShowChild(_clipWindow, 0);
        _ = WebView2Abi.Call(_controller, 4, 0);
        if (!MoveChildTo(_clipWindow, parent))
        {
            return new(new WebViewException(WebViewFailure.ProviderFailure, "Windows could not move the WebView child."));
        }
        _parent = parent;
        _placement = default;
        return default;
    }

    public void SetPlacement(in WebViewPlacement placement) => _pending = placement;

    public void CommitPlacement()
    {
        if (_closed) { return; }
        var placement = _pending;
        _placement = placement;
        bool visible = placement.Visible && _parent != 0;
        if (visible)
        {
            PositionChild(_clipWindow, placement.Clip);
            ConfigureBounds(_controller, placement.BackingBounds, placement.Clip);
            _ = WebView2Abi.Call(_controller, 23);
        }
        _ = WebView2Abi.Call(_controller, 4, visible ? 1 : 0);
        _ = ShowChild(_clipWindow, visible ? 8 : 0);
        _ = Win32.EnableWindow(_clipWindow, placement.AcceptsInput ? 1 : 0);
    }

    public void ChangeFocus(bool focused, WebViewFocusDirection direction)
    {
        if (_closed || _controller == 0) { return; }
        if (focused && _site.AcceptsNativeInput(_placement.Attachment))
        {
            _ = WebView2Abi.Call(_controller, 12, (int)direction);
        }
        else if (!focused && _parent != 0 && Win32.IsChildWindow(_clipWindow, GetFocus()) != 0)
        {
            _ = SetFocus(_parent);
        }
    }

    private void ReportInteropFailure(Exception error) =>
        _site.Application.Posts.Post(new PostedWork(ExceptionDispatchInfo.Capture(error).Throw));
    private Result<IWebViewSession, WebViewException> Refuse(string message) =>
        Refuse(new WebViewException(WebViewFailure.ProviderFailure, message));

    private Result<IWebViewSession, WebViewException> Refuse(WebViewException failure)
    {
        Dispose();
        return new(failure);
    }

    private static WebViewException Failure(string action, int code) =>
        new(WebViewFailure.ProviderFailure, $"{action} failed (HRESULT 0x{code:X8}).");

    private static WebViewException Cancelled() => new(WebViewFailure.Cancelled, "The WebView2 request was cancelled.");

    private static WebViewException Unavailable() =>
        new(WebViewFailure.EngineUnavailable, "Install the Microsoft Edge WebView2 Evergreen Runtime to use this control.");

    public void Dispose()
    {
        if (_closed) { return; }
        _closed = true;
        _lifetime.Cancel();
        CancelDocumentRequests();
        foreach (var entry in _registrations) { _ = WebView2Abi.RemoveHandler(entry.Owner, entry.RemoveSlot, entry.Token); }
        _registrations.Clear();
        foreach (var dialog in _dialogs) { dialog.Dispose(); }
        _dialogs.Clear();
        if (_controller != 0) { _ = WebView2Abi.Call(_controller, 24); }
        WindowsCom.Release(_web);
        WindowsCom.Release(_controller);
        WindowsCom.Release(_environment);
        _web = _controller = _environment = 0;
        if (_clipWindow != 0) { _ = DestroyChild(_clipWindow); _clipWindow = 0; }
        _lifetime.Dispose();
    }

    private readonly record struct Registration(nint Owner, int RemoveSlot, long Token);
}
