using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

// The host view and the engine delegate. Every callback only records its event on the session; the dispatcher delivers it.
internal static unsafe class MacWebViewClasses
{
    [ThreadStatic]
    private static Dictionary<nint, MacWebViewSession>? _sessions;

    internal static nint HostClass { get; private set; }
    internal static nint DelegateClass { get; private set; }

    internal static void Map(nint native, MacWebViewSession session) => (_sessions ??= [])[native] = session;

    internal static void Unmap(nint native) => _sessions?.Remove(native);

    private static MacWebViewSession? Find(nint native) => _sessions?.GetValueOrDefault(native);

    internal static bool EnsureRegistered() => (HostClass != 0 || RegisterHost()) && (DelegateClass != 0 || RegisterDelegate());

    private static string Boolean => RuntimeInformation.ProcessArchitecture == Architecture.X64 ? "c" : "B";

    private static bool RegisterHost()
    {
        nint type = AllocateClass(Class("NSView"), "SoloUIWebViewHost", 0);
        if (type == 0) { return false; }
        if (!Add(type, "isFlipped", (nint)(delegate* unmanaged<nint, nint, byte>)&Flipped, Boolean + "@:")
            || !Add(type, "keyDown:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&KeyDown, "v@:@")
            || !Add(type, "keyUp:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&KeyUp, "v@:@"))
        {
            DisposeClass(type);
            return false;
        }
        RegisterClass(type);
        HostClass = type;
        return true;
    }

    private static bool RegisterDelegate()
    {
        nint type = AllocateClass(Class("NSObject"), "SoloUIWebViewDelegate", 0);
        if (type == 0) { return false; }
        foreach (var name in (ReadOnlySpan<string>)["WKNavigationDelegate", "WKUIDelegate", "WKURLSchemeHandler"])
        {
            nint protocol = Protocol(name);
            if (protocol != 0) { AddProtocol(type, protocol); }
        }
        if (!AddNavigation(type) || !AddInterface(type)
            || !Add(type, "webView:startURLSchemeTask:",
                (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&StartResource, "v@:@@")
            || !Add(type, "webView:stopURLSchemeTask:",
                (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&StopResource, "v@:@@")
            || !Add(type, "observeValueForKeyPath:ofObject:change:context:",
                (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, void>)&Observed, "v@:@@@^v"))
        {
            DisposeClass(type);
            return false;
        }
        RegisterClass(type);
        DelegateClass = type;
        return true;
    }

    private static bool AddNavigation(nint type) =>
        Add(type, "webView:decidePolicyForNavigationAction:decisionHandler:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DecidePolicy, "v@:@@@?")
        && Add(type, "webView:didStartProvisionalNavigation:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&NavigationStarted, "v@:@@")
        && Add(type, "webView:didCommitNavigation:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&NavigationChanged, "v@:@@")
        && Add(type, "webView:didFinishNavigation:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&NavigationChanged, "v@:@@")
        && Add(type, "webView:didFailNavigation:withError:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&NavigationFailed, "v@:@@@")
        && Add(type, "webView:didFailProvisionalNavigation:withError:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&NavigationFailed, "v@:@@@")
        && Add(type, "webViewWebContentProcessDidTerminate:",
            (nint)(delegate* unmanaged<nint, nint, nint, void>)&ContentEnded, "v@:@");

    private static bool AddInterface(nint type) =>
        Add(type, "webView:createWebViewWithConfiguration:forNavigationAction:windowFeatures:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint>)&NewWindow, "@@:@@@@")
        && Add(type, "webView:runJavaScriptAlertPanelWithMessage:initiatedByFrame:completionHandler:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, void>)&Alert, "v@:@@@@?")
        && Add(type, "webView:runJavaScriptConfirmPanelWithMessage:initiatedByFrame:completionHandler:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, void>)&Confirm, "v@:@@@@?")
        && Add(type, "webView:runJavaScriptTextInputPanelWithPrompt:defaultText:initiatedByFrame:completionHandler:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint, void>)&Prompt, "v@:@@@@@?")
        && Add(type, "webView:runOpenPanelWithParameters:initiatedByFrame:completionHandler:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, void>)&OpenPanel, "v@:@@@@?");

    private static bool Add(nint type, string selector, nint implementation, string encoding) =>
        AddMethod(type, Selector(selector), implementation, encoding) != 0;

    [UnmanagedCallersOnly]
    private static void StartResource(nint self, nint command, nint view, nint task) =>
        Guard(self, task, static (session, request) => session.StartResource(request));

    [UnmanagedCallersOnly]
    private static void StopResource(nint self, nint command, nint view, nint task) =>
        Guard(self, task, static (session, request) => session.StopResource(request));

    [UnmanagedCallersOnly]
    private static byte Flipped(nint self, nint command) => 1;

    [UnmanagedCallersOnly]
    private static void KeyDown(nint self, nint command, nint nativeEvent) =>
        Guard(self, nativeEvent, static (session, key) => session.UnhandledKeyDown(key));

    [UnmanagedCallersOnly]
    private static void KeyUp(nint self, nint command, nint nativeEvent)
    {
        // A key-up the page did not handle ends here, like its key-down.
    }

    [UnmanagedCallersOnly]
    private static void DecidePolicy(nint self, nint command, nint view, nint action, nint decision) =>
        Request(self, (action, decision), static (MacWebViewSession session, (nint action, nint decision) call, ref bool taken) =>
            session.DecidePolicy(call.action, call.decision, ref taken), () => MacWebKit.Invoke(decision, 0));

    [UnmanagedCallersOnly]
    private static void NavigationStarted(nint self, nint command, nint view, nint navigation) =>
        Guard(self, 0, static (session, _) => session.NavigationStarted());

    [UnmanagedCallersOnly]
    private static void NavigationChanged(nint self, nint command, nint view, nint navigation) =>
        Guard(self, 0, static (session, _) => session.NavigationChanged());

    [UnmanagedCallersOnly]
    private static void NavigationFailed(nint self, nint command, nint view, nint navigation, nint error) =>
        Guard(self, error, static (session, failure) => session.NavigationFailed(failure));

    [UnmanagedCallersOnly]
    private static void ContentEnded(nint self, nint command, nint view) =>
        Guard(self, 0, static (session, _) => session.ContentEnded());

    [UnmanagedCallersOnly]
    private static nint NewWindow(nint self, nint command, nint view, nint configuration, nint action, nint features)
    {
        Guard(self, action, static (session, request) => session.NewWindowRequested(request));
        return 0;
    }

    [UnmanagedCallersOnly]
    private static void Alert(nint self, nint command, nint view, nint message, nint frame, nint completion) =>
        Request(self, (message, completion), static (MacWebViewSession session, (nint message, nint completion) call, ref bool taken) =>
            session.PageDialog(WebViewDialogKind.Alert, call.message, 0, call.completion, ref taken),
            () => MacWebKit.Invoke(completion));

    [UnmanagedCallersOnly]
    private static void Confirm(nint self, nint command, nint view, nint message, nint frame, nint completion) =>
        Request(self, (message, completion), static (MacWebViewSession session, (nint message, nint completion) call, ref bool taken) =>
            session.PageDialog(WebViewDialogKind.Confirm, call.message, 0, call.completion, ref taken),
            () => MacWebKit.InvokeBoolean(completion, false));

    [UnmanagedCallersOnly]
    private static void Prompt(nint self, nint command, nint view, nint prompt, nint text, nint frame, nint completion) =>
        Request(self, (prompt, text, completion),
            static (MacWebViewSession session, (nint prompt, nint text, nint completion) call, ref bool taken) =>
                session.PageDialog(WebViewDialogKind.Prompt, call.prompt, call.text, call.completion, ref taken),
            () => MacWebKit.Invoke(completion, 0));

    [UnmanagedCallersOnly]
    private static void OpenPanel(nint self, nint command, nint view, nint parameters, nint frame, nint completion) =>
        Request(self, (parameters, completion),
            static (MacWebViewSession session, (nint parameters, nint completion) call, ref bool taken) =>
                session.ChooseFiles(call.parameters, call.completion, ref taken),
            () => MacWebKit.Invoke(completion, 0));

    [UnmanagedCallersOnly]
    private static void Observed(nint self, nint command, nint path, nint target, nint change, nint context) =>
        Guard(self, 0, static (session, _) => session.NavigationChanged());

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Native callback exception boundary.")]
    private static void Guard<T>(nint self, T state, Action<MacWebViewSession, T> callback)
    {
        try
        {
            if (Find(self) is { } session) { callback(session, state); }
        }
        catch (Exception failure)
        {
            MacPlatform.Current?.RecordCallbackFailure(failure);
        }
    }

    private delegate void RequestCallback<T>(MacWebViewSession session, T state, ref bool taken);

    // A request that no live session takes, or whose session fails before taking it, gets the engine's refusal at once,
    // so no WebKit completion is ever left uncalled.
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Native callback exception boundary.")]
    private static void Request<T>(nint self, T state, RequestCallback<T> callback, Action refuse)
    {
        bool taken = false;
        try
        {
            if (Find(self) is { } session) { callback(session, state, ref taken); }
        }
        catch (Exception failure)
        {
            MacPlatform.Current?.RecordCallbackFailure(failure);
        }
        if (taken) { return; }
        try { refuse(); }
        catch (Exception failure) { MacPlatform.Current?.RecordCallbackFailure(failure); }
    }
}
