using System.Drawing;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Controls;

public abstract partial class TextField
{
    private long _touchSelection;
    private long _touchRevision;
    private (TextPosition Start, TextPosition End) _touchWord;
    private bool _showTouchHandles;
    private TextPosition? _fixedTouchEndpoint;

    /// <inheritdoc/>
    protected override TouchGestures SupportedTouchGestures => IsFieldCommand ? TouchGestures.None :
        TouchGestures.Tap | (_edit.HasPreedit ? TouchGestures.None : TouchGestures.Hold) |
        (_edit.Multiline ? TouchGestures.Pan : TouchGestures.None);

    internal override TouchGestures TouchGesturesAt(PointF local) =>
        TouchEndpoint(local) is not null ? TouchGestures.Drag : _fieldBounds.Contains(local) ? DirectTouchGestures : TouchGestures.None;

    /// <inheritdoc/>
    protected override void OnTouchGesture(in TouchGesture gesture)
    {
        if (gesture.Phase is TouchGesturePhase.Completed or TouchGesturePhase.Cancelled && _touchSelection == gesture.ContactId)
        {
            _touchSelection = 0;
            _fixedTouchEndpoint = null;
        }
        if (IsFieldCommand) { return; }
        var point = new PointF(gesture.Position.X - WindowOrigin.X, gesture.Position.Y - WindowOrigin.Y);
        if (gesture.Kind == TouchGestures.Drag)
        {
            UpdateTouchEndpoint(in gesture, point);
            return;
        }
        if (gesture is { Kind: TouchGestures.Tap, Phase: TouchGesturePhase.Completed } &&
            _fieldBounds.Contains(point) && Focus())
        {
            _showTouchHandles = false;
            _edit.SelectTouch(point, word: false, fixedEnd: null, out _, out _);
        }
        if (gesture.Kind != TouchGestures.Hold) { return; }
        if (gesture.Phase == TouchGesturePhase.Started && _touchSelection == 0 &&
            _fieldBounds.Contains(point) && Focus() && !_edit.HasPreedit &&
            _edit.SelectTouch(point, word: true, fixedEnd: null, out var start, out var end))
        {
            _touchSelection = gesture.ContactId;
            _touchRevision = Document.Revision;
            _touchWord = (start, end);
            _showTouchHandles = true;
            Invalidate(Affects.Paint);
        }
        if (gesture.Phase == TouchGesturePhase.Updated && _touchSelection == gesture.ContactId &&
            _touchRevision == Document.Revision && _entry.TryHit(point, out var hit, clamp: true))
        {
            if (hit.Index >= _touchWord.Start.Offset && hit.Index <= _touchWord.End.Offset)
            {
                _edit.SelectRange(_touchWord.Start.Offset, _touchWord.End.Offset - _touchWord.Start.Offset);
            }
            else
            {
                var anchor = hit.Index < _touchWord.Start.Offset ? _touchWord.End : _touchWord.Start;
                _edit.SelectTouch(point, word: false, anchor, out _, out _);
            }
        }
    }

    internal override bool SupportsTouchPanMomentum => _edit.Multiline;

    internal override PointF ConsumeTouchPan(PointF amount) => _edit.Multiline ? _scroll.ConsumeTouchPan(amount) : amount;

    private void RetireTouchSelection()
    {
        _touchSelection = 0;
        _fixedTouchEndpoint = null;
        _showTouchHandles = false;
    }

    private (TextPosition Anchor, TextPosition Active)? TouchRange =>
        _showTouchHandles && HasKeyboardFocus && !IsFieldCommand && !_edit.HasPreedit && _touchRevision == Document.Revision &&
        Surface?.TextSelection.GetMemberRange(_entry.SelectionMember) is { } range && range.Anchor.Offset != range.Active.Offset
            ? range : null;

    private TextPosition? TouchEndpoint(PointF point)
    {
        if (TouchRange is not { } range) { return null; }
        var active = TouchHandle(range.Active);
        var anchor = TouchHandle(range.Anchor);
        return HitsTouchHandle(active, point) ? range.Anchor : HitsTouchHandle(anchor, point) ? range.Active : null;
    }

    private bool HitsTouchHandle(RectangleF handle, PointF point)
    {
        handle = RectangleF.Intersect(handle, _textBounds);
        if (handle.IsEmpty) { return false; }
        handle.Inflate(4, 2);
        return _fieldBounds.Contains(point) && handle.Contains(point);
    }

    private void UpdateTouchEndpoint(in TouchGesture gesture, PointF point)
    {
        if (gesture.Phase == TouchGesturePhase.Started && _touchSelection == 0 && TouchEndpoint(point) is { } fixedEnd)
        {
            _touchSelection = gesture.ContactId;
            _fixedTouchEndpoint = fixedEnd;
        }
        if (gesture.Phase == TouchGesturePhase.Updated && _touchSelection == gesture.ContactId &&
            _touchRevision == Document.Revision && _fixedTouchEndpoint is { } anchor)
        {
            _edit.SelectTouch(new(point.X, point.Y - 3), word: false, anchor, out _, out _);
        }
    }

    private RectangleF TouchHandle(TextPosition position)
    {
        var caret = _entry.InputCaretBounds(position.Offset, position.Affinity);
        return caret.Height > 0 ? new(caret.X + caret.Width / 2 - 3, caret.Bottom - 6, 6, 6) : RectangleF.Empty;
    }
}
