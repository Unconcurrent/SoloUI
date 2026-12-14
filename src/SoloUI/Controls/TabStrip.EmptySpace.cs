using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

internal sealed partial class TabStrip
{
    private EmptyPress? _emptyPress;
    private bool _firstEmptyClick;

    internal override bool KeepsContentFocusOnPress => _emptyPress.HasValue;

    private void BeginEmptyPress(PointerEventArgs args, PointF point)
    {
        bool second = _firstEmptyClick && args.ClickCount == 2;
        _firstEmptyClick = false;
        _emptyPress = args is { Button: PointerButton.Left, Buttons: PointerButtons.Left, Modifiers: KeyModifiers.None } &&
            IsEmptySpace(point) ? new EmptyPress(args.WindowPosition, args.ClickCount == 1, second) : null;
    }

    private void TrackEmptyPress(PointerEventArgs args)
    {
        if (_emptyPress is not { } press) { return; }
        if (args.OutsideSurface || !FitsEmptyPress(press, args.WindowPosition))
        {
            _emptyPress = null;
            return;
        }

        foreach (var point in args.IntermediateWindowPositions)
        {
            if (FitsEmptyPress(press, point)) { continue; }
            _emptyPress = null;
            return;
        }
    }

    private ValueTask FinishEmptyPress(PointerEventArgs args)
    {
        var pending = _emptyPress;
        _emptyPress = null;
        if (pending is not { } press || args.OutsideSurface || args.Modifiers != KeyModifiers.None ||
            !FitsEmptyPress(press, args.WindowPosition)) { return default; }

        _firstEmptyClick = press.StartsPair;
        if (!press.CompletesPair) { return default; }

        args.Handled = true;
        return _view.RaiseEmptyStripDoubleClick();
    }

    private bool FitsEmptyPress(EmptyPress press, PointF point)
    {
        var origin = WindowOrigin;
        float x = point.X - press.WindowPoint.X;
        float y = point.Y - press.WindowPoint.Y;
        float threshold = MathF.Max(0, Surface?.DragThreshold ?? 4);
        return x * x + y * y <= threshold * threshold &&
            IsEmptySpace(new PointF(point.X - origin.X, point.Y - origin.Y));
    }

    private bool IsEmptySpace(PointF point) => LocalBounds.Contains(point) && point.X < HeadersWidth && TabAt(point) < 0;

    private readonly record struct EmptyPress(PointF WindowPoint, bool StartsPair, bool CompletesPair);
}
