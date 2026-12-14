namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsWebView
{
    private readonly HashSet<ScriptDialogDeferral> _dialogs = [];

    private int OnDialog(nint args)
    {
        if (_closed) { return 0; }
        var kind = WebView2Abi.ReadInt(args, 4) switch
        {
            0 => WebViewDialogKind.Alert,
            2 => WebViewDialogKind.Prompt,
            _ => WebViewDialogKind.Confirm,
        };
        _ = Uri.TryCreate(WebView2Abi.ReadString(args, 3), UriKind.Absolute, out var address);
        var request = new WebViewPageDialog(kind, address, WebView2Abi.ReadString(args, 5) ?? "", WebView2Abi.ReadString(args, 7));
        long attachment = _placement.Attachment;
        var cancellation = _lifetime.Token;
        int status = WebView2Abi.ReadPointer(args, 10, out nint deferral);
        if (status < 0 || deferral == 0) { return status; }
        var pending = new ScriptDialogDeferral(args, deferral);
        bool posted = false;
        try
        {
            _dialogs.Add(pending);
            posted = _site.Application.Posts.TryPost(new PostedWork(() => CompleteDialogAsync(pending, attachment, request, cancellation)));
        }
        finally
        {
            if (!posted) { EndDialog(pending); }
        }
        return 0;
    }

    private async ValueTask CompleteDialogAsync(
        ScriptDialogDeferral pending, long attachment, WebViewPageDialog request, CancellationToken cancellation)
    {
        try
        {
            if (_closed) { return; }
            var answer = await _site.ShowPageDialogAsync(attachment, request, cancellation);
            if (answer.Accepted && !cancellation.IsCancellationRequested) { pending.Accept(answer.Text); }
        }
        finally { EndDialog(pending); }
    }

    private void EndDialog(ScriptDialogDeferral pending)
    {
        _dialogs.Remove(pending);
        pending.Dispose();
    }

    private int OnNewWindow(nint args)
    {
        int status = WebView2Abi.Call(args, 6, 1);
        if (status < 0 || _closed || !Uri.TryCreate(WebView2Abi.ReadString(args, 3), UriKind.Absolute, out var address))
        {
            return status;
        }
        long attachment = _placement.Attachment;
        var cancellation = _lifetime.Token;
        _site.Application.Posts.Post(new PostedWork(() => _site.RequestNewWindowAsync(attachment, address, cancellation)));
        return 0;
    }

    private sealed class ScriptDialogDeferral : IDisposable
    {
        private nint _args;
        private readonly nint _deferral;

        internal ScriptDialogDeferral(nint args, nint deferral)
        {
            WebView2Abi.AddRef(args);
            _args = args;
            _deferral = deferral;
        }

        internal void Accept(string? text)
        {
            if (_args == 0) { return; }
            if (text is not null) { _ = WebView2Abi.CallText(_args, 9, text); }
            _ = WebView2Abi.Call(_args, 6);
        }

        public void Dispose()
        {
            nint args = _args;
            if (args == 0) { return; }
            _args = 0;
            _ = WebView2Abi.Call(_deferral, 3);
            WindowsCom.Release(_deferral);
            WindowsCom.Release(args);
        }
    }
}
