using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Text;

internal sealed partial class TextEditingBehavior
{
    private int _selectionUnit;
    private int _unitStart;
    private int _unitEnd;

    internal bool BeginSelection(PointF point, int clickCount)
    {
        _ = Context;
        ArgumentOutOfRangeException.ThrowIfLessThan(clickCount, 1);
        ValidatePoint(point);
        Synchronize();
        if (!_client.TextSelectable || _client.Text.Length == 0 || !_client.TextBounds.Contains(point)) { return false; }
        using var lease = Acquire();
        TextLayoutBuffer layout = lease.Value;
        TextHitTest hit = Hit(layout, point);
        if (!hit.IsInside || !_owner.Focus()) { return false; }
        _active = true;
        _selectionUnit = Math.Min(clickCount, 3);
        _preferredX = null;
        if (_selectionUnit == 1) { Changed(_state.Collapse(hit.Index, hit.Affinity)); }
        else
        {
            var (start, length) = SelectionRange(layout, hit);
            Changed(_state.SelectRange(start, length));
        }

        _unitStart = _state.SelectionStart;
        _unitEnd = _unitStart + _state.SelectionLength;
        return true;
    }

    internal bool ExtendSelection(PointF point)
    {
        _ = Context;
        ValidatePoint(point);
        Synchronize();
        if (_selectionUnit == 0 || !_owner.IsFocused || !_client.TextSelectable) { return false; }
        using var lease = Acquire();
        TextLayoutBuffer layout = lease.Value;
        TextHitTest hit = Hit(layout, point);
        _preferredX = null;
        if (_selectionUnit == 1) { Changed(_state.Extend(hit.Index, hit.Affinity)); }
        else
        {
            var (start, length) = SelectionRange(layout, hit);
            int end = start + length;
            Changed(start < _unitStart
                ? _state.Select(_unitEnd, start, TextAffinity.Backward, TextAffinity.Forward)
                : _state.Select(_unitStart, Math.Max(end, _unitEnd), TextAffinity.Forward, TextAffinity.Backward));
        }

        return true;
    }

    internal void EndSelectionGesture(bool preservePendingCandidate = false)
    {
        _selectionUnit = _unitStart = _unitEnd = 0;
        ResetPointerOperation(preservePendingCandidate);
    }

    private static void ValidatePoint(PointF point)
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y)) { throw new ArgumentOutOfRangeException(nameof(point)); }
    }

    private TextHitTest Hit(TextLayoutBuffer layout, PointF point)
    {
        DevicePoint origin = TextRenderer.Placement(_client.TextBounds, layout.Width, layout.Height,
            _client.HorizontalTextAlignment, _client.VerticalTextAlignment);
        return layout.Geometry.HitTest(new((float)(point.X - origin.X), (float)(point.Y - origin.Y)));
    }

    private (int Start, int Length) SelectionRange(TextLayoutBuffer layout, TextHitTest hit)
    {
        if (_selectionUnit == 2) { return _state.WordRange(hit.Index, hit.Affinity); }
        BufferLine line = layout.Lines[hit.LineIndex];
        return (line.Start, line.ConsumedLength);
    }
}
