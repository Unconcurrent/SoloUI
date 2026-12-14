using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

internal sealed partial class TabStrip
{
    private long _touchHeader;
    private bool _touchOverflow;

    protected override TouchGestures SupportedTouchGestures => TouchGestures.Drag;

    protected override void OnTouchGesture(in TouchGesture gesture)
    {
        var point = new PointF(gesture.Position.X - WindowOrigin.X, gesture.Position.Y - WindowOrigin.Y);
        if (gesture.Phase == TouchGesturePhase.Started)
        {
            BeginHeaderTouch(gesture.ContactId, point);
            return;
        }
        if (_touchHeader != gesture.ContactId) { return; }
        if (gesture.Phase == TouchGesturePhase.Updated)
        {
            if (_drag is null && !_pressedClose && _pressedPage is { } pressed && IsPressLive(pressed) &&
                Window is { } window && _view.Pages.IndexOf(pressed) is var origin && origin >= 0 && origin < _count &&
                CrossedHeaderTouchSlop(in gesture))
            {
                BeginHeaderDrag(pressed, origin, window, gesture.Position);
            }
            else { FollowHeader(gesture.Position); }
        }
        else { EndHeaderTouch(in gesture, point); }
    }

    private void BeginHeaderTouch(long contact, PointF point)
    {
        if (_touchHeader != 0 || _pressedPage is not null || Surface?.Host is not { } host) { return; }
        if (OverflowBounds.Contains(point))
        {
            _touchHeader = contact;
            _touchOverflow = true;
            return;
        }
        int index = TabAt(point);
        if (index < 0) { return; }
        var page = _view.Pages[index];
        _touchHeader = contact;
        _selectedBeforePress = _view.SelectedPage;
        _pressedPage = page;
        _pressedAttachment = page.Attachment;
        _pressedHost = host;
        _pressedClose = IsOverClose(index, point);
        var tab = TabBounds(index);
        _pressHotspot = new(point.X - tab.X, point.Y - tab.Y);
        _press.PressPointer();
        if (!_pressedClose) { _ = _view.ActivateHeader(page); }
    }

    private void EndHeaderTouch(in TouchGesture gesture, PointF point)
    {
        bool completed = gesture.Phase == TouchGesturePhase.Completed;
        _touchHeader = 0;
        if (_touchOverflow)
        {
            _touchOverflow = false;
            if (completed && !CrossedHeaderTouchSlop(in gesture) && OverflowBounds.Contains(point) && Surface?.Host is { } host)
            {
                OpenOverflow(host, keyboard: false, host.Root.Router.CaptureInvocation(this, InvocationKind.Touch));
            }
            return;
        }

        if (_drag is not null) { FinishDrag(completed ? gesture.Position : null, cancelStock: !completed); }
        else if (completed && _pressedClose && _pressedPage is { CanClose: true } page && IsPressLive(page) &&
            TabAt(point) is var index && index >= 0 && _view.Pages[index] == page && IsOverClose(index, point) &&
            _pressedHost is { } showing)
        {
            int attachment = _pressedAttachment;
            showing.Application.Dispatcher.Post(() => _view.RequestCloseAsync(page, attachment, showing));
        }
        _pressedPage = null;
        _press.Cancel();
    }

    private static bool CrossedHeaderTouchSlop(in TouchGesture gesture)
    {
        float dx = gesture.Position.X - gesture.Start.X;
        float dy = gesture.Position.Y - gesture.Start.Y;
        return dx * dx + dy * dy > 64;
    }
}
