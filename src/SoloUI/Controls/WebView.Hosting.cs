using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI.Controls;

public sealed partial class WebView
{
    internal void TrackShowing(SurfaceRoot? showing)
    {
        if (showing == _tracked) { return; }
        var previous = _tracked;
        _tracked = showing;
        previous?.RemoveWebView(this);
        showing?.AddWebView(this);
        EndAttachment(_session);
        if (_session is { } session)
        {
            var result = session.SetHost(null);
            if (!result.IsSuccess)
            {
                RetireEngine(WebViewStatus.Failed, result.Error);
            }
        }
    }

    internal void PreparePlacement(IPlatformSurface native, Size pixels, float scale)
    {
        if (_tracked?.Host is not { } host) { return; }
        var bounds = PhysicalBounds;
        var clip = Rectangle.Intersect(WindowFrame.ClipOf(this), new Rectangle(Point.Empty, pixels));
        var visible = clip.Width > 0 && clip.Height > 0 && IsVisibleInTree;
        if (_prepared.BackingBounds.Size != bounds.Size || _prepared.Scale != scale)
        {
            ++_viewportRevision;
            DropFrame();
        }

        var origin = WindowOrigin;
        _prepared = new(_attachment, _viewportRevision, new(origin, Bounds.Size), bounds, clip, scale,
            visible, visible && CanTakeInput && !host.Root.Owner.IsModalBlocked);
        if (_site is null && visible && Status is not (WebViewStatus.Unavailable or WebViewStatus.Failed))
        {
            var site = new Site(this, host.Application);
            _site = site;
            host.Application.Dispatcher.Post(() => OpenAsync(site, native));
        }
    }

    internal bool StagePlacement()
    {
        if (_session is not { } session || _tracked?.Host?.Native is not { } current) { return false; }
        if (_attachedNative != current)
        {
            var moved = session.SetHost(current);
            if (!moved.IsSuccess)
            {
                RetireEngine(WebViewStatus.Failed, moved.Error);
                return false;
            }
            _attachedNative = current;
            _prepared = _prepared with { Attachment = _attachment };
        }
        if (_hasPresented && _presented == _prepared && _staged is null) { return false; }
        if (!_prepared.AcceptsInput) { RetireBufferedInput(session).ThrowIfAny(); }
        if (_hasPresented && _presented.Visible && !_prepared.Visible && _prepared.Attachment == _presented.Attachment)
        {
            CancelNativeUi();
            _prepared = _prepared with { Attachment = _attachment };
        }
        if (_session != session || _attachedNative != current) { return false; }
        if (_staged != _prepared)
        {
            _staged = _prepared;
            session.SetPlacement(_prepared);
        }
        return true;
    }

    private WebViewPlacement? _staged;

    internal void CommitPlacement()
    {
        if (_staged is not { } staged || _session is not { } session) { return; }
        _staged = null;
        var previouslyAdmitted = _hasPresented && _presented.AcceptsInput && _presented.Attachment == staged.Attachment;
        _presented = staged;
        _hasPresented = true;
        if (staged.Visible) { _attachmentLifetime ??= new(); }
        session.CommitPlacement();
        if (!staged.Visible)
        {
            _pageCursor = null;
            Surface?.RevalidateFocus();
        }
        else if (IsFocused && staged.AcceptsInput && !previouslyAdmitted)
        {
            _pendingFocus ??= WebViewFocusDirection.Programmatic;
        }
        RestoreNativeFocus();
        Surface?.UpdateTextInputRecipient();
        Surface?.RelocateTextInput(_textInput);
    }

    internal void RetireShowing(SurfaceRoot showing)
    {
        if (_tracked == showing) { RetireEngine(WebViewStatus.Detached); }
    }

    private IPlatformSurface? _attachedNative;

    private void EndAttachment(IWebViewSession? session)
    {
        _hasPresented = false;
        _staged = null;
        _pendingFocus = null;
        _attachedNative = null;
        Site? site = null;
        if (_session is null)
        {
            site = _site;
            _site = null;
        }
        var failures = RetireBufferedInput(session);
        failures.Capture(this, static view => view.CancelNativeUi());
        failures.Capture(this, static view => view.DropFrame());
        failures.Capture(site, static retired => retired?.Dispose());
        failures.ThrowIfAny();
    }

    private void CancelNativeUi()
    {
        ++_attachment;
        var lifetime = _attachmentLifetime;
        _attachmentLifetime = null;
        if (lifetime is null) { return; }
        using (lifetime) { lifetime.Cancel(); }
    }

    private async ValueTask OpenAsync(Site site, IPlatformSurface native)
    {
        if (!site.IsCurrent) { return; }
        var token = site.Token;
        SetStatus(WebViewStatus.Opening);
        if (!site.IsCurrent) { return; }
        var opened = await native.OpenWebViewAsync(site, new(_dataMode, _allowPageDrops), token);
        if (!site.IsCurrent)
        {
            if (opened.IsSuccess) { opened.Value.Dispose(); }
            return;
        }
        if (!opened.IsSuccess)
        {
            var status = opened.Error.Reason == WebViewFailure.EngineUnavailable ? WebViewStatus.Unavailable : WebViewStatus.Failed;
            RetireEngine(status, opened.Error);
            return;
        }
        _session = opened.Value;
        _attachedNative = native;
        SetStatus(WebViewStatus.Ready);
        _tracked?.RequestFrame();
        await SubmitRequestedAsync(site);
    }

    private async ValueTask SubmitRequestedAsync(Site site)
    {
        if (_session is not { } session || !site.IsCurrent || _requested is not { } command ||
            _submittedVersion == _requestVersion) { return; }
        _submittedVersion = _requestVersion;
        var result = await session.RunAsync(command, site.Token);
        if (!result.IsSuccess && site.IsCurrent) { Failure = result.Error; }
    }

    private bool AcceptsNativeInput(long attachment) =>
        _hasPresented && _attachment == attachment && _presented.Attachment == attachment &&
        _presented.AcceptsInput && CanTakeInput &&
        _tracked?.Host is { IsActive: true, IsRetiring: false } && _tracked.Owner.IsModalBlocked == false;

    private bool AcceptsUi(long attachment) =>
        _hasPresented && _attachment == attachment && _presented.Attachment == attachment &&
        _presented.Visible && _attachmentLifetime is not null;

    private bool CanPresentFrame(IWebViewFrame frame) =>
        _hasPresented && _presented.Visible && _prepared.Visible && frame.Attachment == _attachment &&
        frame.Attachment == _presented.Attachment &&
        frame.ViewportRevision == _viewportRevision && frame.ViewportRevision == _presented.ViewportRevision;

    private WebViewFocusDirection? _pendingFocus;

    internal override void FocusEntered()
    {
        if (!_followingNativeFocus)
        {
            _pendingFocus = Surface?.WebViewFocusDirection ?? WebViewFocusDirection.Programmatic;
            RestoreNativeFocus();
        }
    }

    internal override void FocusLeft()
    {
        _pendingFocus = null;
        if (!_followingNativeFocus) { _session?.ChangeFocus(false, WebViewFocusDirection.Programmatic); }
    }

    internal void RestoreNativeFocus()
    {
        if (_pendingFocus is not { } direction || !IsFocused || _session is not { } session || !AcceptsNativeInput(_attachment))
        {
            return;
        }
        _pendingFocus = null;
        session.ChangeFocus(true, direction);
    }

    /// <inheritdoc/>
    protected override Cursor? CursorAt(PointF localPoint) =>
        _session is { OwnsNativeInput: true } ? Cursor.NativeChild : _pageCursor ?? base.CursorAt(localPoint);
}
