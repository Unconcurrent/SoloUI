using System.Drawing;
using SoloUI.Input;
using Bitmap = SoloUI.Drawing.Bitmap;

namespace SoloUI.Platform;

// Physical coordinates are relative to the showing. Preserve the full backing bounds when the visible clip shrinks.
internal readonly record struct WebViewPlacement(
    long Attachment, long ViewportRevision, RectangleF Bounds, Rectangle BackingBounds, Rectangle Clip, float Scale,
    bool Visible, bool AcceptsInput);

internal enum WebViewPointerKind { Down, Move, Up }
internal enum WebViewFocusDirection { Programmatic, Forward, Backward }
internal enum WebViewCommandKind { Navigate, LoadHtml, Back, Forward, Reload }
internal enum WebViewDialogKind { Alert, Confirm, Prompt }

internal readonly record struct WebViewCommand(WebViewCommandKind Kind, Uri? Address = null, string? Html = null);
internal readonly record struct WebViewPageDialog(WebViewDialogKind Kind, Uri? Address, string Message, string? DefaultText);
internal readonly record struct WebViewDialogReply(bool Accepted, string? Text = null);
internal readonly record struct WebViewOptions(WebViewDataMode DataMode, bool AllowPageDrops);

// PublishFrame always transfers ownership. The site disposes stale frames and displaced frames after their last paint.
// If frames are coalesced before paint, damage from the displaced frame must be retained or the whole view invalidated.
internal interface IWebViewFrame : IDisposable
{
    long Attachment { get; }
    long ViewportRevision { get; }
    Bitmap Image { get; }
    ReadOnlyMemory<Rectangle> Damage { get; }
}

internal readonly record struct WebViewOption(string Text, bool Enabled, bool Selected, bool GroupLabel);

internal interface IWebViewOptionMenu : IDisposable
{
    void HandleKey(KeyEventArgs key);
}

// Callbacks run on the owning dispatcher. An attachment value guards callbacks tied to a particular showing.
internal interface IWebViewSite
{
    Application Application { get; }
    WebResourceTable? Resources => null;
    void PublishNavigation(WebViewNavigation navigation);
    void PublishFailure(WebViewException error);
    void PublishFrame(IWebViewFrame frame);
    void FocusEntered(long attachment);
    void FocusLeft(long attachment);
    bool MoveFocusOutside(long attachment, WebViewFocusDirection direction);
    bool TryReservedShortcut(long attachment, Key key, KeyModifiers modifiers, bool repeat);
    void RouteUnhandledKey(long attachment, in KeyInput key);
    bool AcceptsNativeInput(long attachment);
    void RefreshTextInput(long attachment, bool restart);
    void PublishCursor(long attachment, Cursor? cursor);
    bool AllowNavigation(Uri address, CancellationToken cancellationToken);
    ValueTask<bool> AllowNavigationAsync(Uri address, CancellationToken cancellationToken) =>
        new(AllowNavigation(address, cancellationToken));
    ValueTask RequestNewWindowAsync(long attachment, Uri address, CancellationToken cancellationToken);
    ValueTask<WebViewDialogReply> ShowPageDialogAsync(long attachment, WebViewPageDialog request, CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<string>> ChooseFilesAsync(long attachment, bool multiple, CancellationToken cancellationToken);
    IWebViewOptionMenu? ShowOptions(long attachment, RectangleF anchor, IReadOnlyList<WebViewOption> rows, Action<int?> finished) => null;
}

// The session owns the document across hide and supported moves. SetPlacement runs at the matched handoff.
internal interface IWebViewSession : IDisposable
{
    Result<WebViewException> SetHost(IPlatformSurface? surface);
    void SetPlacement(in WebViewPlacement placement);
    void CommitPlacement() { }
    void ChangeFocus(bool focused, WebViewFocusDirection direction);
    ValueTask<Result<WebViewException>> RunAsync(WebViewCommand command, CancellationToken cancellationToken);
    ValueTask<Result<string?, WebViewException>> ExecuteScriptAsync(string source, CancellationToken cancellationToken);

    // A native child owns native IME. A buffered view returns an editable snapshot and consumes borrowed edits
    // synchronously through its SoloUI TextInputPart, which owns revision validation and composition retirement.
    TextInputRequest? TextInput => null;
    void ApplyTextInput(in TextInputEdit edit) { }
    void EndTextInput() { }

    // Native child providers receive input directly. Buffered providers participate in the normal routed control path.
    bool OwnsNativeInput => false;
    // A delivered Down owns that key until Up or cancellation; the return value controls routed bubbling.
    bool HandleKey(KeyEventArgs key, bool isDown) => false;
    void CancelKeyGestures() { }
    // A handled Down owns that button until Up or cancellation. Cancellation must release all page-side presses.
    bool HandlePointer(PointerEventArgs pointer, WebViewPointerKind kind) => false;
    void CancelPointerGesture() { }
    void PointerLeft() { }
    bool HandleWheel(WheelEventArgs wheel) => false;
}
