using SoloUI.Input;
using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed partial class MacWebViewSession
{
    private const nint _policyCancel = 0;
    private const nint _policyAllow = 1;
    private const nint _urlCancelled = -999;
    private readonly List<ScriptCall> _scripts = [];

    // Delivered on the dispatcher by the platform, never on a WebKit stack.
    internal void Deliver()
    {
        if (_disposed) { return; }
        if (_navigationChanged)
        {
            _navigationChanged = false;
            _site.PublishNavigation(Snapshot());
        }
        while (_notices.Count != 0 && !_disposed)
        {
            var notice = _notices[0];
            _notices.RemoveAt(0);
            notice();
        }
    }

    private void Queue(Action notice)
    {
        _notices.Add(notice);
        _platform.Wake();
    }

    internal void NavigationChanged()
    {
        _navigationChanged = true;
        _platform.Wake();
    }

    private WebViewNavigation Snapshot() => new(ReadUrl(Get(_webView, Selector("URL"))),
        Boolean(_webView, Selector("isLoading")) != 0,
        Boolean(_webView, Selector("canGoBack")) != 0,
        Boolean(_webView, Selector("canGoForward")) != 0,
        Text(Get(_webView, Selector("title"))),
        _navigationFailure);

    internal void NavigationStarted()
    {
        _navigationFailure = null;
        NavigationChanged();
    }

    // A failed page is a navigation outcome; the engine itself stays usable.
    internal void NavigationFailed(nint error)
    {
        if (Get(error, Selector("code")) == _urlCancelled) { return; }
        string message = Text(Get(error, Selector("localizedDescription"))) ?? "WebKit could not load the page.";
        _navigationFailure = new WebViewException(WebViewFailure.ProviderFailure, message);
        NavigationChanged();
    }

    internal void ContentEnded() => Queue(() => _site.PublishFailure(
        new WebViewException(WebViewFailure.ProviderFailure, "The web content process ended. Reload the page to continue.")));

    // Each request method sets taken once WebKit's completion is answered or registered, so a later failure never
    // answers it a second time and an earlier one still gets the caller's refusal.
    internal void DecidePolicy(nint action, nint decision, ref bool taken)
    {
        // Frames inside the page follow the decision made for the main frame.
        nint frame = Get(action, Selector("targetFrame"));
        Uri? address = frame != 0 && Boolean(frame, Selector("isMainFrame")) == 0 ? null
            : ReadUrl(Get(Get(action, Selector("request")), Selector("URL")));
        if (address is null)
        {
            taken = true;
            MacWebKit.Invoke(decision, _policyAllow);
            return;
        }
        nint block = MacWebKit.CopyBlock(decision);
        long token = _requests.Add(() => Answer(block, _policyCancel));
        taken = true;
        if (token != 0) { Queue(() => _ = AskNavigation(token, block, address)); }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Application answers settle one engine request.")]
    private async Task AskNavigation(long token, nint block, Uri address)
    {
        bool allowed = false;
        try { allowed = await _site.AllowNavigationAsync(address, _lifetime.Token); }
        catch (OperationCanceledException) { }
        catch (Exception failure) { _platform.RecordCallbackFailure(failure); }
        if (_requests.TryTake(token)) { Answer(block, allowed ? _policyAllow : _policyCancel); }
    }

    private static void Answer(nint block, nint value)
    {
        try { MacWebKit.Invoke(block, value); }
        finally { MacWebKit.ReleaseBlock(block); }
    }

    internal void NewWindowRequested(nint action)
    {
        if (ReadUrl(Get(Get(action, Selector("request")), Selector("URL"))) is not { } address) { return; }
        long attachment = _attachment;
        Queue(() => _ = AskNewWindow(attachment, address));
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "A new-window request has no engine answer.")]
    private async Task AskNewWindow(long attachment, Uri address)
    {
        try { await _site.RequestNewWindowAsync(attachment, address, _lifetime.Token); }
        catch (OperationCanceledException) { }
        catch (Exception failure) { _platform.RecordCallbackFailure(failure); }
    }

    internal void PageDialog(WebViewDialogKind kind, nint message, nint defaultText, nint completion, ref bool taken)
    {
        var request = new WebViewPageDialog(kind, ReadUrl(Get(_webView, Selector("URL"))), Text(message) ?? string.Empty,
            kind == WebViewDialogKind.Prompt ? Text(defaultText) : null);
        nint block = MacWebKit.CopyBlock(completion);
        long token = _requests.Add(() => AnswerDialog(kind, block, default));
        taken = true;
        long attachment = _attachment;
        if (token != 0) { Queue(() => _ = AskDialog(token, attachment, block, request)); }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Application answers settle one engine request.")]
    private async Task AskDialog(long token, long attachment, nint block, WebViewPageDialog request)
    {
        WebViewDialogReply reply = default;
        try { reply = await _site.ShowPageDialogAsync(attachment, request, _lifetime.Token); }
        catch (OperationCanceledException) { }
        catch (Exception failure) { _platform.RecordCallbackFailure(failure); }
        if (_requests.TryTake(token)) { AnswerDialog(request.Kind, block, reply); }
    }

    private static void AnswerDialog(WebViewDialogKind kind, nint block, WebViewDialogReply reply)
    {
        try
        {
            switch (kind)
            {
                case WebViewDialogKind.Alert:
                    MacWebKit.Invoke(block);
                    break;
                case WebViewDialogKind.Confirm:
                    MacWebKit.InvokeBoolean(block, reply.Accepted);
                    break;
                default:
                    if (reply.Accepted)
                    {
                        using var text = new MacString(reply.Text ?? string.Empty);
                        MacWebKit.Invoke(block, text.Handle);
                    }
                    else { MacWebKit.Invoke(block, 0); }
                    break;
            }
        }
        finally { MacWebKit.ReleaseBlock(block); }
    }

    internal void ChooseFiles(nint parameters, nint completion, ref bool taken)
    {
        bool multiple = Boolean(parameters, Selector("allowsMultipleSelection")) != 0;
        nint block = MacWebKit.CopyBlock(completion);
        long token = _requests.Add(() => Answer(block, 0));
        taken = true;
        long attachment = _attachment;
        if (token != 0) { Queue(() => _ = AskFiles(token, attachment, block, multiple)); }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Application answers settle one engine request.")]
    private async Task AskFiles(long token, long attachment, nint block, bool multiple)
    {
        IReadOnlyList<string> files = [];
        try { files = await _site.ChooseFilesAsync(attachment, multiple, _lifetime.Token); }
        catch (OperationCanceledException) { }
        catch (Exception failure) { _platform.RecordCallbackFailure(failure); }
        if (!_requests.TryTake(token)) { return; }
        if (files.Count == 0)
        {
            Answer(block, 0);
            return;
        }
        using var pool = new MacAutoreleasePool();
        nint urls = Get(Class("NSMutableArray"), Selector("array"));
        foreach (var file in files)
        {
            using var path = new MacString(file);
            Send(urls, Selector("addObject:"), Get(Class("NSURL"), Selector("fileURLWithPath:"), path.Handle));
        }
        Answer(block, urls);
    }

    // Keys the page did not handle come back up the responder chain to the host.
    internal void UnhandledKeyDown(nint nativeEvent)
    {
        if (_disposed || _surface is not { } surface) { return; }
        var modifiers = MacKeys.Modifiers((nuint)Get(nativeEvent, Selector("modifierFlags")));
        if (EditingAction(nativeEvent, modifiers) is { } action)
        {
            nint application = Get(Class("NSApplication"), Selector("sharedApplication"));
            _ = SendAction(application, Selector("sendAction:to:from:"), Selector(action), 0, _host);
            return;
        }
        var key = surface.ReadKey(nativeEvent, down: true);
        long attachment = _attachment;
        Queue(() => _site.RouteUnhandledKey(attachment, key));
    }

    private static string? EditingAction(nint nativeEvent, KeyModifiers modifiers)
    {
        if ((modifiers & (KeyModifiers.Meta | KeyModifiers.Control | KeyModifiers.Alt)) != KeyModifiers.Meta) { return null; }
        string? key = Text(Get(nativeEvent, Selector("charactersIgnoringModifiers")));
        if (key is not { Length: 1 }) { return null; }
        bool shift = (modifiers & KeyModifiers.Shift) != 0;
        return char.ToLowerInvariant(key[0]) switch
        {
            'x' when !shift => "cut:",
            'c' when !shift => "copy:",
            'v' when !shift => "paste:",
            'a' when !shift => "selectAll:",
            'z' => shift ? "redo:" : "undo:",
            _ => null,
        };
    }

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial byte SendAction(nint receiver, nint selector, nint action, nint target, nint sender);

    private static Uri? ReadUrl(nint url) =>
        Text(Get(url, Selector("absoluteString"))) is { } text && Uri.TryCreate(text, UriKind.Absolute, out var address)
            ? address : null;

    private static string? Text(nint value)
    {
        if (value == 0 || Boolean(value, Selector("isKindOfClass:"), Class("NSString")) == 0) { return null; }
        int length = checked((int)Get(value, Selector("length")));
        if (length == 0) { return string.Empty; }
        var characters = new char[length];
        MacServices.CopyText(value, characters);
        return new string(characters);
    }
}
