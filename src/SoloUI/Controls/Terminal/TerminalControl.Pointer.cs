using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private const int _pointerStackLimit = 16;

    private static readonly Dictionary<string, Cursor> _pointerShapes = new(StringComparer.Ordinal)
    {
        ["default"] = Cursor.Arrow,
        ["text"] = Cursor.IBeam,
        ["pointer"] = Cursor.Hand,
        ["progress"] = Cursor.Progress,
        ["wait"] = Cursor.Wait,
        ["crosshair"] = Cursor.Crosshair,
        ["move"] = Cursor.Move,
        ["not-allowed"] = Cursor.NotAllowed,
        ["grab"] = Cursor.Grab,
        ["grabbing"] = Cursor.Grabbing,
        ["ew-resize"] = Cursor.ResizeHorizontal,
        ["ns-resize"] = Cursor.ResizeVertical,
        ["nwse-resize"] = Cursor.ResizeTopLeftBottomRight,
        ["nesw-resize"] = Cursor.ResizeTopRightBottomLeft,
        ["alias"] = Cursor.Alias,
        ["cell"] = Cursor.Cell,
        ["copy"] = Cursor.Copy,
        ["help"] = Cursor.Help,
        ["no-drop"] = Cursor.NoDrop,
        ["vertical-text"] = Cursor.VerticalText,
        ["zoom-in"] = Cursor.ZoomIn,
        ["zoom-out"] = Cursor.ZoomOut,
        ["e-resize"] = Cursor.ResizeEast,
        ["n-resize"] = Cursor.ResizeNorth,
        ["ne-resize"] = Cursor.ResizeNorthEast,
        ["nw-resize"] = Cursor.ResizeNorthWest,
        ["s-resize"] = Cursor.ResizeSouth,
        ["se-resize"] = Cursor.ResizeSouthEast,
        ["sw-resize"] = Cursor.ResizeSouthWest,
        ["w-resize"] = Cursor.ResizeWest,
    };

    private readonly List<string?> _mainPointers = [];
    private readonly List<string?> _alternatePointers = [];

    private List<string?> PointerStack => _screen.IsAlternate ? _alternatePointers : _mainPointers;
    private string? PointerName => PointerStack is { Count: > 0 } stack ? stack[^1] : null;

    /// <inheritdoc/>
    protected override Cursor? CursorAt(PointF localPoint)
    {
        if (!GridBounds.Contains(localPoint)) { return base.CursorAt(localPoint); }
        if (_hoveredLink.HasValue) { return Cursor.Hand; }
        return PointerName is { } active ? _pointerShapes[active] : base.CursorAt(localPoint);
    }

    internal override Cursor? CaptureCursor => _dragging ? Cursor.IBeam : base.CaptureCursor;

    private void ApplyPointerOsc(string payload)
    {
        char operation = payload.Length > 0 && payload[0] is '>' or '<' or '?' or '=' ? payload[0] : '=';
        string value = payload.Length > 0 && payload[0] == operation ? payload[1..] : payload;
        var stack = PointerStack;
        switch (operation)
        {
            case '?':
                var replies = value.Split(',').Select(QueryPointer);
                QueueReply("\u001b]22;" + string.Join(',', replies) + "\u001b\\");
                return;
            case '>':
                foreach (string shape in value.Split(','))
                {
                    if (!_pointerShapes.ContainsKey(shape)) { continue; }
                    if (stack.Count == _pointerStackLimit) { stack.RemoveAt(0); }
                    stack.Add(shape);
                }
                break;
            case '<':
                if (stack.Count > 0) { stack.RemoveAt(stack.Count - 1); }
                break;
            default:
                if (value.Length != 0 && !_pointerShapes.ContainsKey(value)) { return; }
                string? name = value.Length == 0 ? null : value;
                if (stack.Count > 0) { stack[^1] = name; }
                else if (name is not null) { stack.Add(name); }
                break;
        }
        Surface?.Router.ResolveCursor();
    }

    private string QueryPointer(string name) => name switch
    {
        "__current__" => PointerName ?? "0",
        "__default__" or "__grabbed__" => "default",
        _ => _pointerShapes.ContainsKey(name) ? "1" : "0",
    };

    private void ResetPointers()
    {
        _mainPointers.Clear();
        _alternatePointers.Clear();
        Surface?.Router.ResolveCursor();
    }
}
