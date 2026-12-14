using System.Runtime.InteropServices;

namespace SoloUI.Platform.Linux;

internal sealed partial class WpeWebView
{
    private WebViewPendingRequests _attachmentRequests = new();
    private CancellationTokenSource _attachmentCancellation = new();
    private WebViewException? _navigationFailure;

    private unsafe void ConnectRequests()
    {
        Connect(_web, "load-changed", (nint)(delegate* unmanaged<nint, int, nint, void>)&LoadChanged);
        Connect(_web, "notify::title", (nint)(delegate* unmanaged<nint, nint, nint, void>)&NavigationChanged);
        Connect(_web, "notify::uri", (nint)(delegate* unmanaged<nint, nint, nint, void>)&NavigationChanged);
        Connect(_web, "decide-policy", (nint)(delegate* unmanaged<nint, nint, int, nint, int>)&DecidePolicy);
        Connect(_web, "load-failed", (nint)(delegate* unmanaged<nint, int, nint, nint, nint, int>)&LoadFailed);
        Connect(_web, "web-process-terminated", (nint)(delegate* unmanaged<nint, int, nint, void>)&ProcessTerminated);
        Connect(_web, "script-dialog", (nint)(delegate* unmanaged<nint, nint, nint, int>)&PageDialog);
        Connect(_web, "run-file-chooser", (nint)(delegate* unmanaged<nint, nint, nint, int>)&FileChooser);
    }

    public ValueTask<Result<WebViewException>> RunAsync(WebViewCommand command, CancellationToken cancellationToken)
    {
        if (_closed || cancellationToken.IsCancellationRequested) { return new(new Result<WebViewException>(Cancelled())); }
        switch (command)
        {
            case (WebViewCommandKind.Navigate, { } uri, _): WpeNative.Navigate(_web, uri.AbsoluteUri); break;
            case (WebViewCommandKind.LoadHtml, var baseUri, { } html): WpeNative.LoadHtml(_web, html, baseUri?.AbsoluteUri); break;
            case (WebViewCommandKind.Back, _, _): WpeNative.GoBack(_web); break;
            case (WebViewCommandKind.Forward, _, _): WpeNative.GoForward(_web); break;
            case (WebViewCommandKind.Reload, _, _): WpeNative.Reload(_web); break;
            default: throw new InvalidOperationException("The WebView command has no matching arguments.");
        }
        return default;
    }

    private Uri? CurrentAddress => ReadUri(WpeNative.GetUri(_web));

    private static Uri? ReadUri(nint uri) => Uri.TryCreate(WpeGObject.Text(uri), UriKind.Absolute, out var address) ? address : null;

    private void PublishNavigation() => site.PublishNavigation(new(CurrentAddress, WpeNative.IsLoading(_web) != 0,
        WpeNative.CanGoBack(_web) != 0, WpeNative.CanGoForward(_web) != 0, WpeGObject.Text(WpeNative.GetTitle(_web)),
        _navigationFailure));

    private void RefuseNavigation(Uri address)
    {
        _navigationFailure = new(WebViewFailure.NavigationRefused, "The application refused this navigation.")
        {
            NavigationAddress = address,
        };
        Queue(PublishNavigation);
    }

    private int OnPolicy(nint decision, int kind)
    {
        const int navigation = 0;
        const int newWindow = 1;
        if (kind is not (navigation or newWindow)) { return 0; }
        var address = ReadUri(WpeNative.RequestUri(WpeNative.NavigationRequest(WpeNative.NavigationAction(decision))));
        if (address is null) { WpeNative.IgnorePolicy(decision); return 1; }
        if (kind == newWindow)
        {
            WpeNative.IgnorePolicy(decision);
            long attachment = _placement.Attachment;
            var cancellation = _attachmentCancellation.Token;
            _ = site.Application.Posts.TryPost(new PostedWork(() => site.RequestNewWindowAsync(attachment, address, cancellation)));
            return 1;
        }

        var pending = _navigationRequests;
        _ = WpeGObject.Ref(decision);
        long token = pending.Add(() => SettlePolicy(decision, allow: false));
        if (!site.Application.Posts.TryPost(new PostedWork(() => ResolvePolicy(decision, address, pending, token)))
            && pending.TryTake(token))
        {
            SettlePolicy(decision, allow: false);
        }
        return 1;
    }

    private readonly WebViewPendingRequests _navigationRequests = new();

    private void ResolvePolicy(nint decision, Uri address, WebViewPendingRequests pending, long token)
    {
        if (!pending.TryTake(token)) { return; }
        bool permitted = false;
        try
        {
            var result = site.AllowNavigation(address, default);
            permitted = result && !_closed;
            if (!permitted && !_closed) { RefuseNavigation(address); }
        }
        finally { SettlePolicy(decision, permitted); }
    }

    private static void SettlePolicy(nint decision, bool allow)
    {
        if (allow) { WpeNative.UsePolicy(decision); }
        else { WpeNative.IgnorePolicy(decision); }
        WpeGObject.Unref(decision);
    }

    private void RetireAttachmentRequests()
    {
        FinishOption(null);
        var cancellation = _attachmentCancellation;
        var pending = _attachmentRequests;
        if (!_closed)
        {
            _attachmentCancellation = new();
            _attachmentRequests = new();
        }
        var failures = default(CleanupFailures);
        failures.Capture(pending, static requests => requests.CancelAll());
        failures.Capture(cancellation, static source => source.Cancel());
        cancellation.Dispose();
        failures.ThrowIfAny();
    }

    private int OnDialog(nint dialog)
    {
        int kind = WpeNative.DialogType(dialog);
        var request = new WebViewPageDialog(kind == 3 ? WebViewDialogKind.Confirm : (WebViewDialogKind)kind, CurrentAddress,
            WpeGObject.Text(WpeNative.DialogMessage(dialog)) ?? string.Empty,
            kind == 2 ? WpeGObject.Text(WpeNative.DialogDefault(dialog)) : null);
        var pending = _attachmentRequests;
        long attachment = _placement.Attachment;
        var cancellation = _attachmentCancellation.Token;
        _ = WpeNative.RefDialog(dialog);
        long token = pending.Add(() => SettleDialog(dialog, request.Kind, default));
        if (!site.Application.Posts.TryPost(new PostedWork(
            () => ResolveDialog(attachment, request, pending, token, dialog, cancellation))) && pending.TryTake(token))
        {
            SettleDialog(dialog, request.Kind, default);
        }
        return 1;
    }

    private async ValueTask ResolveDialog(long attachment, WebViewPageDialog request, WebViewPendingRequests pending,
        long token, nint dialog, CancellationToken cancellation)
    {
        WebViewDialogReply reply = default;
        try { reply = await site.ShowPageDialogAsync(attachment, request, cancellation); }
        finally { if (pending.TryTake(token)) { SettleDialog(dialog, request.Kind, reply); } }
    }

    private static void SettleDialog(nint dialog, WebViewDialogKind kind, WebViewDialogReply reply)
    {
        if (kind == WebViewDialogKind.Confirm) { WpeNative.SetDialogConfirmed(dialog, reply.Accepted ? 1 : 0); }
        else if (kind == WebViewDialogKind.Prompt && reply.Accepted) { WpeNative.SetDialogText(dialog, reply.Text ?? string.Empty); }
        WpeNative.CloseDialog(dialog);
        WpeNative.UnrefDialog(dialog);
    }

    private int OnFileChooser(nint request)
    {
        var pending = _attachmentRequests;
        long attachment = _placement.Attachment;
        var cancellation = _attachmentCancellation.Token;
        bool multiple = WpeNative.ChooseMultiple(request) != 0;
        _ = WpeGObject.Ref(request);
        long token = pending.Add(() => SettleFiles(request, []));
        if (!site.Application.Posts.TryPost(new PostedWork(
            () => ResolveFiles(attachment, multiple, pending, token, request, cancellation))) && pending.TryTake(token))
        {
            SettleFiles(request, []);
        }
        return 1;
    }

    private async ValueTask ResolveFiles(long attachment, bool multiple, WebViewPendingRequests pending,
        long token, nint request, CancellationToken cancellation)
    {
        IReadOnlyList<string> files = [];
        try { files = await site.ChooseFilesAsync(attachment, multiple, cancellation); }
        finally { if (pending.TryTake(token)) { SettleFiles(request, files); } }
    }

    private static unsafe void SettleFiles(nint request, IReadOnlyList<string> files)
    {
        try
        {
            if (files.Count == 0) { WpeNative.CancelFiles(request); return; }
            var paths = new nint[files.Count + 1];
            try
            {
                for (int i = 0; i < files.Count; ++i) { paths[i] = WpeGObject.Duplicate(files[i]); }
                fixed (nint* items = paths) { WpeNative.SelectFiles(request, (nint)items); }
            }
            finally { foreach (nint path in paths) { WpeGObject.Free(path); } }
        }
        finally { WpeGObject.Unref(request); }
    }

    [UnmanagedCallersOnly]
    private static int DecidePolicy(nint web, nint decision, int kind, nint data)
    {
        var owner = Owner(data);
        try { return owner.OnPolicy(decision, kind); }
        catch (Exception error) when (owner.HaveReported(error)) { WpeNative.IgnorePolicy(decision); return 1; }
    }

    [UnmanagedCallersOnly]
    private static void LoadChanged(nint web, int phase, nint data)
    {
        var owner = Owner(data);
        try
        {
            // Both a provisional navigation and its document commit retire earlier Tab replies.
            if (phase is 0 or 2)
            {
                ++owner._inputDocument;
                owner._pendingTab = null;
            }
            if (phase == 0)
            {
                owner.CancelDocumentRequests();
                owner._navigationFailure = null;
            }
            owner.Queue(owner.PublishNavigation);
        }
        catch (Exception error) when (owner.HaveReported(error)) { }
    }

    [UnmanagedCallersOnly]
    private static void NavigationChanged(nint web, nint property, nint data)
    {
        var owner = Owner(data);
        try { owner.Queue(owner.PublishNavigation); }
        catch (Exception error) when (owner.HaveReported(error)) { }
    }

    [UnmanagedCallersOnly]
    private static unsafe int LoadFailed(nint web, int phase, nint uri, nint error, nint data)
    {
        var owner = Owner(data);
        try
        {
            var native = (WpeGObject.Error*)error;
            if (native->Code is not (302 or 102))
            {
                owner._navigationFailure = new(WebViewFailure.ProviderFailure,
                    WpeGObject.Text(native->Message) ?? "WPE could not load the page.")
                {
                    NavigationAddress = ReadUri(uri),
                };
            }
            owner.Queue(owner.PublishNavigation);
        }
        catch (Exception unexpected) when (owner.HaveReported(unexpected)) { }
        return 1;
    }

    [UnmanagedCallersOnly]
    private static void ProcessTerminated(nint web, int reason, nint data)
    {
        var owner = Owner(data);
        try
        {
            owner.Queue(() => owner.ReportProcessFailure(reason));
        }
        catch (Exception error) when (owner.HaveReported(error)) { }
    }

    private void ReportProcessFailure(int reason) =>
        site.PublishFailure(Failure($"The WPE page process stopped ({reason}). Retry to recover."));

    [UnmanagedCallersOnly]
    private static int PageDialog(nint web, nint dialog, nint data)
    {
        var owner = Owner(data);
        try { return owner.OnDialog(dialog); }
        catch (Exception error) when (owner.HaveReported(error)) { return 0; }
    }

    [UnmanagedCallersOnly]
    private static int FileChooser(nint web, nint request, nint data)
    {
        var owner = Owner(data);
        try { return owner.OnFileChooser(request); }
        catch (Exception error) when (owner.HaveReported(error)) { return 0; }
    }
}
