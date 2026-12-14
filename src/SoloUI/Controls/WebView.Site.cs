using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI.Controls;

public sealed partial class WebView
{
    private HashSet<Shortcut>? _reservedShortcuts;

    /// <summary>Reserves or releases a window shortcut while this view receives native keyboard input.</summary>
    /// <param name="shortcut">The shortcut to route to the window.</param>
    /// <param name="reserved">True to reserve the shortcut for the application.</param>
    public void ReserveShortcut(Shortcut shortcut, bool reserved = true)
    {
        VerifyMutable();
        if (reserved) { (_reservedShortcuts ??= []).Add(shortcut); }
        else { _reservedShortcuts?.Remove(shortcut); }
    }

    private sealed class Site(WebView view, Application application) : IWebViewSite, IDisposable
    {
        private readonly CancellationTokenSource _retired = new();
        internal bool IsCurrent => ReferenceEquals(view._site, this) && !view.IsDisposed;
        internal CancellationToken Token => _retired.Token;
        public Application Application => application;
        public WebResourceTable? Resources => IsCurrent && view._requested is { Kind: WebViewCommandKind.LoadHtml }
            ? view._resources : null;

        public void PublishNavigation(WebViewNavigation navigation)
        {
            if (!IsCurrent || view._session is null || view.Navigation == navigation) { return; }
            view.Navigation = navigation;
            view._navigationChanged.Raise(navigation);
        }

        public void PublishFailure(WebViewException error)
        {
            if (!IsCurrent) { return; }
            view.RetireEngine(WebViewStatus.Failed, error);
        }

        public void PublishFrame(IWebViewFrame frame)
        {
            if (!IsCurrent || !view.CanPresentFrame(frame))
            {
                frame.Dispose();
                return;
            }
            var superseded = view._frame;
            view._frame = frame;
            superseded?.Dispose();
            view.Invalidate(Affects.Paint);
        }

        public bool AcceptsNativeInput(long attachment) => IsCurrent && view.AcceptsNativeInput(attachment);

        public void FocusEntered(long attachment)
        {
            if (!AcceptsNativeInput(attachment)) { return; }
            view._pendingFocus = null;
            view._followingNativeFocus = true;
            try { view.Surface?.SetFocus(view); }
            finally { view._followingNativeFocus = false; }
        }

        public void FocusLeft(long attachment)
        {
            if (!AcceptsNativeInput(attachment) || !view.IsFocused) { return; }
            view._followingNativeFocus = true;
            try { view.Surface?.SetFocus(null); }
            finally { view._followingNativeFocus = false; }
        }

        public bool MoveFocusOutside(long attachment, WebViewFocusDirection direction)
        {
            if (!AcceptsNativeInput(attachment) || view.Surface is not { } surface || !view.IsFocused) { return false; }
            surface.MoveFocus(direction != WebViewFocusDirection.Backward);
            return !view.IsFocused;
        }

        public bool TryReservedShortcut(long attachment, Key key, KeyModifiers modifiers, bool repeat)
        {
            if (repeat || !AcceptsNativeInput(attachment) || view.Surface?.Shortcuts is not { } shortcuts) { return false; }
            var shortcut = new Shortcut(key, modifiers);
            if (view._reservedShortcuts?.Contains(shortcut) != true || !shortcuts.Contains(shortcut)) { return false; }
            return application.Posts.TryPost(new PostedWork(() =>
            {
                if (AcceptsNativeInput(attachment)) { shortcuts.TryRaise(key, modifiers, default); }
            }));
        }

        public void RouteUnhandledKey(long attachment, in KeyInput key)
        {
            if (!AcceptsNativeInput(attachment)) { return; }
            var snapshot = key;
            application.Posts.Post(new PostedWork(() =>
            {
                if (AcceptsNativeInput(attachment)) { view.Surface?.Host?.KeyboardKey(snapshot); }
            }));
        }

        public void RefreshTextInput(long attachment, bool restart)
        {
            if (!IsCurrent || view._attachment != attachment || view.Surface is not { } surface) { return; }
            surface.UpdateTextInputRecipient();
            view._textInput.RefreshTextInput(restart, null);
        }

        public void PublishCursor(long attachment, Cursor? cursor)
        {
            if (!IsCurrent || view._attachment != attachment) { return; }
            view._pageCursor = cursor;
            view.Surface?.Router.CursorChanged(view);
        }

        public bool AllowNavigation(Uri address, CancellationToken cancellationToken)
        {
            if (!IsCurrent || cancellationToken.IsCancellationRequested) { return false; }
            var args = new WebViewNavigationRequest(address);
            view._navigationStarting.InvokeSynchronous(args);
            return IsCurrent && !cancellationToken.IsCancellationRequested && !args.Cancel;
        }

        public async ValueTask RequestNewWindowAsync(long attachment, Uri address, CancellationToken cancellationToken)
        {
            if (!AcceptsUi(attachment) || view.Window is not { } owner || view._attachmentLifetime is not { } lifetime) { return; }
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
            if (linked.IsCancellationRequested) { return; }
            var request = new WebViewNewWindowRequest(owner, address, linked.Token);
            await AwaitHandlerAsync(view._newWindowRequested, request, linked.Token);
        }

        public async ValueTask<WebViewDialogReply> ShowPageDialogAsync(
            long attachment, WebViewPageDialog request, CancellationToken cancellationToken)
        {
            if (!AcceptsUi(attachment) || view.Window is not { } owner || view._attachmentLifetime is not { } lifetime)
            {
                return default;
            }
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
            if (linked.IsCancellationRequested) { return default; }
            var args = new WebViewPageDialogRequest(owner, (WebViewPageDialogKind)request.Kind, request.Address,
                request.Message, request.DefaultText, linked.Token);
            bool handled = await AwaitHandlerAsync(view._pageDialogRequested, args, linked.Token);
            if (!handled || !AcceptsUi(attachment) || linked.IsCancellationRequested) { return default; }
            if (args.Handled) { return new(args.Accepted, args.Text); }
            using var dialog = new Dialog { Title = "Web page", Size = new SizeF(460, 184) };
            var body = new StackPanel { Dock = Edges.Fill, Padding = new(16), Spacing = 10 };
            body.Controls.Add(new Label { Text = request.Message, Wrapping = Text.TextWrapping.Wrap });
            TextBox? draft = request.Kind == WebViewDialogKind.Prompt ? new TextBox { Text = request.DefaultText ?? "" } : null;
            if (draft is not null) { body.Controls.Add(draft); }
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = Alignment.End, Spacing = 8 };
            var accept = new Button { Text = Strings.OK, Style = ButtonStyle.Primary };
            accept.Click += (_, _) => { dialog.DialogResult = DialogResult.OK; return default; };
            actions.Controls.Add(accept);
            dialog.DefaultButton = accept;
            if (request.Kind == WebViewDialogKind.Alert) { dialog.CancelButton = accept; }
            else
            {
                var cancel = new Button { Text = Strings.Cancel };
                cancel.Click += (_, _) => { dialog.DialogResult = DialogResult.Cancel; return default; };
                actions.Controls.Add(cancel);
                dialog.CancelButton = cancel;
            }
            body.Controls.Add(actions);
            dialog.Controls.Add(body);
            var showing = dialog.ShowDialogAsync(owner);
            using var registration = linked.Token.Register(() => application.Posts.Post(new PostedWork(() =>
            {
                if (!dialog.IsDisposed) { dialog.DialogResult = DialogResult.Cancel; }
            })));
            draft?.Focus();
            var chosen = await showing;
            return AcceptsUi(attachment) && !linked.IsCancellationRequested && chosen.IsSuccess && chosen.Value == DialogResult.OK
                ? new(true, draft?.Text) : default;
        }

        public async ValueTask<IReadOnlyList<string>> ChooseFilesAsync(long attachment, bool multiple, CancellationToken cancellationToken)
        {
            if (!AcceptsUi(attachment) || view.Window is not { IsFileDialogOpen: false } owner ||
                view._attachmentLifetime is not { } lifetime)
            {
                return [];
            }
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
            if (linked.IsCancellationRequested) { return []; }
            using var wake = linked.Token.Register(() => application.Posts.Post(new PostedWork(static () => { })));
            var chosen = await OpenFileDialog.ShowCoreAsync(owner, new(), multiple, linked.Token);
            return AcceptsUi(attachment) && !linked.IsCancellationRequested && chosen.IsSuccess ? chosen.Value : [];
        }

        public IWebViewOptionMenu? ShowOptions(long attachment, RectangleF anchor, IReadOnlyList<WebViewOption> rows,
            Action<int?> finished)
        {
            if (!AcceptsUi(attachment) || !AcceptsNativeInput(attachment) || rows.Count == 0 || view.Window is null) { return null; }
            var choices = new PageOptions(finished);
            if (choices.Open(view, anchor, rows)) { return choices; }
            choices.Dispose();
            return null;
        }

        private bool AcceptsUi(long attachment) => IsCurrent && view.AcceptsUi(attachment);

        private async ValueTask<bool> AwaitHandlerAsync<T>(UIEvent<T> handlers, T request, CancellationToken token)
        {
            var outcome = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            application.Boundary.Observe(InvokeAsync());
            try { return await outcome.Task.WaitAsync(token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }

            async ValueTask InvokeAsync()
            {
                bool answered = false;
                try
                {
                    await handlers.InvokeAsync(request);
                    answered = true;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                finally { outcome.TrySetResult(answered); }
            }
        }

        public void Dispose()
        {
            using (_retired) { _retired.Cancel(); }
        }
    }
}
