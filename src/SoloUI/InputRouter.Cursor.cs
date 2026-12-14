using System.Drawing;
using SoloUI.Input;

namespace SoloUI;

/// <content>Cursor resolution (section 7): the capture holder's kept cursor, otherwise the live hit path's.</content>
internal sealed partial class InputRouter
{
    /// <summary>
    /// Resolves the cursor per section 7 and shows it when it changed: the capture holder keeps the cursor resolved when
    /// capture began; otherwise the live hit path decides.
    /// </summary>
    public void ResolveCursor() => ResolveCursorCapturing().ThrowIfAny();

    // Resolves the cursor during teardown, returning a throwing hook's failure instead of skipping what follows.
    private CleanupFailures ResolveCursorCapturing()
    {
        var failures = default(CleanupFailures);
        try
        {
            ResolveCursorCore();
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        return failures;
    }

    private Cursor? _toolboxCursor;

    internal void SetToolboxCursor(Cursor? cursor)
    {
        if (ReferenceEquals(_toolboxCursor, cursor)) { return; }
        _toolboxCursor = cursor;
        ResolveCursor();
    }

    private void ResolveCursorCore()
    {
        var capture = Capture;
        var design = (_pointerInside || capture is not null) && ReferenceEquals(_surface.Owner, _surface.Root)
            ? _surface.Owner.ActiveDesignSurface?.LayoutCursor?.Invoke(_lastPointer, capture is not null) : null;
        var ordinary = design ?? (capture is { } holder ? CursorOfCapture(holder) : ResizeCursor() ?? CursorOfHitPath());
        var resolved = _toolboxCursor is not null && (_pointerInside || Capture is not null) ? _toolboxCursor : ordinary;
        if (!ReferenceEquals(resolved, _shownCursor))
        {
            _shownCursor = resolved;
            if (!ReferenceEquals(resolved, Cursor.NativeChild)) { _surface.Host?.Native?.SetCursor(resolved); }
        }
    }

    private Cursor CursorOfCapture(Control holder)
    {
        if (holder.CaptureCursor is not { } cursor) { return _capturedCursor; }
        return BusyOnPath(holder) ? Cursor.Progress : cursor;
    }

    /// <summary>Reacts to a control's Cursor changing: the capture holder's replaces the kept cursor; any change resolves again.</summary>
    public void CursorChanged(Control control)
    {
        if (control == Capture)
        {
            var gesture = _gesture;
            var declaration = control.Cursor;
            var cursor = declaration ?? CursorOnOwnerPath(control, _capturePosition);
            if (Capture == control && _gesture == gesture && ReferenceEquals(control.Cursor, declaration))
            {
                _capturedCursor = cursor;
            }
        }

        ResolveCursor();
    }

    // The cursor from the live hit path: the nearest enabled control decides, since a disabled one hides what it covers.
    private Cursor CursorOfHitPath()
    {
        if (!_pointerInside || HitTest(_lastPointer) is not { } hit)
        {
            return Cursor.Arrow;
        }

        var start = FirstEnabled(hit);
        if (BusyOnPath(start)) { return Cursor.Progress; }

        if (start is Window window && ResizeCursor(window.ResizeEdgesAt(_lastPointer)) is { } resize)
        {
            return resize;
        }

        for (var control = start; control is not null; control = control.Parent)
        {
            if (control.CursorAtWindowPoint(_lastPointer) is { } cursor)
            {
                return cursor;
            }
        }

        return Cursor.Arrow;
    }

    // Capture keeps the original region. A drag claimant may also use its live point if it lies inside the owner.
    private static Cursor CursorOnOwnerPath(Control owner, PointF position, PointF? fallback = null)
    {
        for (Control? control = owner; control is not null; control = control.Parent)
        {
            var cursor = Inside(control, position) ? control.CursorAtWindowPoint(position)
                : fallback is { } live && Inside(control, live) ? control.CursorAtWindowPoint(live)
                : control.Cursor;
            if (cursor is not null) { return cursor; }
        }

        return Cursor.Arrow;
    }

    private static bool Inside(Control control, PointF windowPoint)
    {
        var origin = control.WindowOrigin;
        return control.LocalBounds.Contains(new PointF(windowPoint.X - origin.X, windowPoint.Y - origin.Y));
    }

    private static bool BusyOnPath(Control? control)
    {
        for (; control is not null; control = control.Parent)
        {
            if ((control.Flags & InteractionFlags.Busy) != 0) { return true; }
        }

        return false;
    }

    private static Cursor? ResizeCursor(Edges edges) => edges switch
    {
        Edges.Left or Edges.Right => Cursor.ResizeHorizontal,
        Edges.Top or Edges.Bottom => Cursor.ResizeVertical,
        (Edges.Left | Edges.Top) or (Edges.Right | Edges.Bottom) => Cursor.ResizeTopLeftBottomRight,
        (Edges.Right | Edges.Top) or (Edges.Left | Edges.Bottom) => Cursor.ResizeTopRightBottomLeft,
        _ => null,
    };

    // The control above every disabled one on the hit path: a disabled control absorbs input for the controls it covers.
    private static Control? FirstEnabled(Control hit)
    {
        Control? start = hit;
        for (Control? control = hit; control is not null; control = control.Parent)
        {
            if (!control.Enabled)
            {
                start = control.Parent;
            }
        }

        return start;
    }

    // Over the border of a window whose chrome SoloUI draws, the cursor shows the resize it would start.
    private Cursor? ResizeCursor()
    {
        if (!_pointerInside || _surface.Root is not Window window)
        {
            return null;
        }

        return window.ResizeEdgesAt(_lastPointer) switch
        {
            Edges.None => null,
            Edges.Left or Edges.Right => Cursor.ResizeHorizontal,
            Edges.Top or Edges.Bottom => Cursor.ResizeVertical,
            Edges.Top | Edges.Left or Edges.Bottom | Edges.Right => Cursor.ResizeTopLeftBottomRight,
            _ => Cursor.ResizeTopRightBottomLeft,
        };
    }
}
