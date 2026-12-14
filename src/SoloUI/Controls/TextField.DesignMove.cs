using System.Drawing;
using SoloUI.Text;

namespace SoloUI.Controls;

public abstract partial class TextField
{
    internal bool UsesSettledEditorMove => HasExplicitSize &&
        (GetType() == typeof(TextArea) || GetType() == typeof(SearchBox));

    internal bool HasStockDesignMoveLayout =>
        GetType() == typeof(TextBox) && Children.IsEmpty && Document.Length != 0 && _error.Length == 0
        && !HasKeyboardFocus && _dropPreview is null && _entry.Projection is not { Active: true } && !_entry.HasStyles
        && CompositionIfAny?.Parts.Count == 9 && HasStockDesignMoveParts;

    private bool HasStockDesignMoveParts =>
        CompositionIfAny is { Parts: [var bg, var entry, var hint, var error, var scroll, var edit, var input, var caret, var binding, ..] }
        && bg.Part is Background face && ReferenceEquals(face.Field, this) && bg.Layer == CompositionLayer.Background
        && entry.Part == _entry && entry.Layer == CompositionLayer.Content
        && hint.Part == _placeholder && hint.Layer == CompositionLayer.Content
        && error.Part == _errorMessage && error.Layer == CompositionLayer.Content
        && scroll.Part == _scroll && scroll.Layer == CompositionLayer.Content
        && edit.Part == _edit && edit.Layer == CompositionLayer.Content
        && input.Part == _edit.TextInput && input.Layer == CompositionLayer.Content
        && caret.Part is Caret caretPaint && ReferenceEquals(caretPaint.Field, this) && caret.Layer == CompositionLayer.Overlay
        && binding.Part is not VisualPart;

    internal bool CanProjectEditorResize =>
        !IsBusy && !HasKeyboardFocus && _dropPreview is null && _entry.Projection is not { Active: true } &&
        HasStockDesignMoveParts &&
        this switch
        {
            TextArea area when GetType() == typeof(TextArea) => area.HasStockResizeGutter &&
                Children is [var vertical, var horizontal] && ReferenceEquals(vertical, _verticalBar) &&
                ReferenceEquals(horizontal, _horizontalBar),
            TextBox when GetType() == typeof(TextBox) => CompositionIfAny?.Parts.Count == 9 && Children.IsEmpty,
            _ => HasStockResizeAdornments,
        };

    internal virtual bool HasStockResizeAdornments => false;

    internal virtual (FieldAdornment First, FieldAdornment Second) ReadResizeAdornments(SizeF size, RectangleF field) =>
        default;

    internal readonly record struct FieldAdornment(FieldIcon? Icon, RectangleF Bounds);

    internal (ScrollBar? Vertical, ScrollBar? Horizontal) ResizeFieldBars => (_verticalBar, _horizontalBar);

    internal FieldLayout ReadEditorResize(SizeF size) => ReadFieldLayout(size);

    internal ((long X, long Y) Pixels, (long X, long Y) Limit) ReadEditorResizeScroll(FieldLayout layout, float scale) =>
        _scroll.ProjectGeometry(layout.Extent, layout.Entry.Size, scale);

    internal void PaintEditorResize(in PaintContext context, TextRenderer renderer, TextFieldResizePaint paint)
    {
        PaintFieldBackground(context, paint.Field);
        _entry.PaintDesignMove(this, context, renderer, paint.Entry, paint.Offset);
        if (Document.Length == 0) { _placeholder.PaintDesignMove(this, context, renderer, paint.Entry); }
        if (_error.Length != 0) { _errorMessage.PaintDesignMove(this, context, renderer, paint.Error); }
    }

    internal SizeF MeasureDesignMoveField(SizeF available) => MeasureCore(available);

    internal void PaintDesignMove(in PaintContext context, TextRenderer renderer, RectangleF bounds)
    {
        var view = ReadEntryBounds(bounds.Size);
        var content = _entry.MeasureDisplayed(view.Width);
        var extent = new SizeF(content.Width + context.Theme.Metrics.BorderWidth, content.Height);
        var offset = _scroll.ProjectRendered(extent, view.Size, context.Canvas.Scale);
        PaintFieldBackground(context, bounds);
        _entry.PaintDesignMove(this, context, renderer, view, offset);
    }
}
