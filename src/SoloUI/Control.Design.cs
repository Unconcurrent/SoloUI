using System.Drawing;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI;

public abstract partial class Control
{
    /// <summary>The immutable design declarations shared by every control.</summary>
    public static DesignTable<Control> DesignInfo { get; } = DesignTable.Extend<Control>(baseTable: null, factory: null)
        .Value(nameof(Name), static control => control.Name, static (control, value) => control.Name = value,
            static (Control control, out string value) => control.ReadNameDeclaration(out value),
            static control => control.Set(ref control._name, null, Affects.None), CodeWriters.StringLiteral)
        .Value(nameof(Location), static control => control.Location, static (control, value) => control.Location = value,
            static (Control control, out PointF value) => ReadValue(control._location, out value),
            static control => control.SetLocationRequest(null), CodeWriters.Point)
        .Value(nameof(Size), static control => control.Size, static (control, value) => control.Size = value,
            static (Control control, out SizeF value) => ReadValue(control._size, out value),
            static control => control.SetResizePlacement(ref control._size, null), CodeWriters.Size)
        .Value(nameof(MinimumSize), static control => control.MinimumSize, static (control, value) => control.MinimumSize = value,
            static (Control control, out SizeF value) => ReadValue(control._minimumSize, out value),
            static control => control.SetPlacement(ref control._minimumSize, null), CodeWriters.Size)
        .Value(nameof(MaximumSize), static control => control.MaximumSize, static (control, value) => control.MaximumSize = value,
            static (Control control, out SizeF value) => ReadValue(control._maximumSize, out value),
            static control => control.SetPlacement(ref control._maximumSize, null), CodeWriters.Size)
        .Value(nameof(HorizontalAlignment), static control => control.HorizontalAlignment,
            static (control, value) => control.HorizontalAlignment = value,
            static (Control control, out Alignment value) => ReadValue(control._horizontalAlignment, out value),
            static control => control.SetPlacement(ref control._horizontalAlignment, null),
            static (_, value) => $"global::SoloUI.Alignment.{value}")
        .Value(nameof(VerticalAlignment), static control => control.VerticalAlignment,
            static (control, value) => control.VerticalAlignment = value,
            static (Control control, out Alignment value) => ReadValue(control._verticalAlignment, out value),
            static control => control.SetPlacement(ref control._verticalAlignment, null),
            static (_, value) => $"global::SoloUI.Alignment.{value}")
        .Value(nameof(Dock), static control => control.Dock, static (control, value) => control.Dock = value,
            static (Control control, out Edges value) => ReadValue(control._dock, out value),
            static control => control.SetPlacement(ref control._dock, null), WriteEdges)
        .Value(nameof(Anchor), static control => control.Anchor, static (control, value) => control.Anchor = value,
            static (Control control, out Edges value) => ReadValue(control._anchor, out value),
            static control => control.SetPlacement(ref control._anchor, null), WriteEdges)
        .Value(nameof(Visible), static control => control.Visible, static (control, value) => control.Visible = value,
            static (Control control, out bool value) => ReadValue(control._visible, out value),
            static control => control.SetVisibleRequest(null), CodeWriters.Boolean)
        .Value(nameof(Enabled), static control => control.Enabled, static (control, value) => control.Enabled = value,
            static (Control control, out bool value) => ReadValue(control._enabled, out value),
            static control => control.SetEnabledRequest(null), CodeWriters.Boolean)
        .Reference(nameof(ContextMenu), static control => control.ContextMenu, static (control, value) => control.ContextMenu = value)
        .Value(nameof(AllowDrop), static control => control.AllowDrop, static (control, value) => control.AllowDrop = value,
            static (Control control, out bool value) => ReadValue(control._allowDrop, out value),
            static control => control.SetAllowDropRequest(null), CodeWriters.Boolean)
        .Value(nameof(Focusable), static control => control.Focusable, static (control, value) => control.Focusable = value,
            static (Control control, out bool value) => ReadValue(control._focusable, out value),
            static control => control.ResetFocusable(), CodeWriters.Boolean)
        .Value(nameof(TabStop), static control => control.TabStop, static (control, value) => control.TabStop = value,
            static (Control control, out bool value) => ReadValue(control._tabStop, out value),
            static control => control.ResetTabStop(), CodeWriters.Boolean)
        .Value(nameof(PointerFocusable), static control => control.PointerFocusable,
            static (control, value) => control.PointerFocusable = value,
            static (Control control, out bool value) => ReadValue(control._pointerFocusable, out value),
            static control => control.ResetPointerFocusable(), CodeWriters.Boolean)
        .Value<int?>(nameof(TabIndex), static control => control.TabIndex, static (control, value) => control.TabIndex = value,
            static (Control control, out int? value) => (value = control.TabIndex).HasValue,
            static control => control.TabIndex = null,
            static (context, value) => value is { } index ? CodeWriters.WholeNumber(context, index) : "null")
        .Value(nameof(Margin), static control => control.Margin, static (control, value) => control.Margin = value,
            static (Control control, out Thickness value) => ReadValue(control._margin, out value),
            static control => control.ResetMargin(), CodeWriters.Spacing)
        .Value(nameof(Padding), static control => control.Padding, static (control, value) => control.Padding = value,
            static (Control control, out Thickness value) => ReadValue(control._padding, out value),
            static control => control.ResetPadding(), CodeWriters.Spacing)
        .Value(nameof(ForeColor), static control => control.ForeColor, static (control, value) => control.ForeColor = value,
            static (Control control, out Color value) => ReadColor(control._foreColor, out value),
            static control => control.ForeColor = Color.Empty, CodeWriters.Color)
        .Value(nameof(BackColor), static control => control.BackColor, static (control, value) => control.BackColor = value,
            static (Control control, out Color value) => ReadColor(control._backColor, out value),
            static control => control.BackColor = Color.Empty, CodeWriters.Color)
        .Value<Font?>(nameof(Font), static control => control.Font, static (control, value) => control.Font = value,
            static (Control control, out Font? value) => (value = control._font) is not null,
            static control => control.Font = null, static (context, value) => value is null ? "null" : context.Font(value))
        .Value<Cursor?>(nameof(Cursor), static control => control.Cursor, static (control, value) => control.Cursor = value,
            static (Control control, out Cursor? value) => (value = control._cursor) is not null,
            static control => control.Cursor = null, static (context, value) => value is null ? "null" : context.Cursor(value))
        .Slot(nameof(ToolTip), static control => control.ToolTip, static (control, value) => control.ToolTip = value)
        .Value<string?>(nameof(ToolTipText), static control => control.ToolTipText, static (control, value) => control.ToolTipText = value,
            static (Control control, out string? value) => (value = control._toolTipText) is not null,
            static control => control.ToolTipText = null,
            static (context, value) => value is null ? "null" : CodeWriters.StringLiteral(context, value))
        .Value(nameof(SelectionBoundary), static control => control.SelectionBoundary,
            static (control, value) => control.SelectionBoundary = value,
            static (Control control, out TextSelectionBoundary value) => ReadValue(control._selectionBoundary, out value),
            static control => control.ResetSelectionBoundary(), WriteSelectionBoundary)
        .Event<PointerEventArgs>(nameof(PointerDown), static (control, handler) => control.PointerDown += handler,
            static (control, handler) => control.PointerDown -= handler, isDefault: false)
        .Event<PointerEventArgs>(nameof(PointerMove), static (control, handler) => control.PointerMove += handler,
            static (control, handler) => control.PointerMove -= handler, isDefault: false)
        .Event<PointerEventArgs>(nameof(PointerUp), static (control, handler) => control.PointerUp += handler,
            static (control, handler) => control.PointerUp -= handler, isDefault: false)
        .Event<PointerEventArgs>(nameof(PointerEnter), static (control, handler) => control.PointerEnter += handler,
            static (control, handler) => control.PointerEnter -= handler, isDefault: false)
        .Event<PointerEventArgs>(nameof(PointerLeave), static (control, handler) => control.PointerLeave += handler,
            static (control, handler) => control.PointerLeave -= handler, isDefault: false)
        .Event<WheelEventArgs>(nameof(Wheel), static (control, handler) => control.Wheel += handler,
            static (control, handler) => control.Wheel -= handler, isDefault: false)
        .Event<KeyEventArgs>(nameof(KeyDown), static (control, handler) => control.KeyDown += handler,
            static (control, handler) => control.KeyDown -= handler, isDefault: false)
        .Event<KeyEventArgs>(nameof(KeyUp), static (control, handler) => control.KeyUp += handler,
            static (control, handler) => control.KeyUp -= handler, isDefault: false)
        .Event<DragEventArgs>(nameof(DragEnter), static (control, handler) => control.DragEnter += handler,
            static (control, handler) => control.DragEnter -= handler, isDefault: false)
        .Event<DragEventArgs>(nameof(DragOver), static (control, handler) => control.DragOver += handler,
            static (control, handler) => control.DragOver -= handler, isDefault: false)
        .Event<DragEventArgs>(nameof(DragLeave), static (control, handler) => control.DragLeave += handler,
            static (control, handler) => control.DragLeave -= handler, isDefault: false)
        .Event<DragEventArgs>(nameof(DragDrop), static (control, handler) => control.DragDrop += handler,
            static (control, handler) => control.DragDrop -= handler, isDefault: false)
        .Build();

    /// <summary>Gets the immutable design declarations for this control type.</summary>
    public virtual DesignTable Design => DesignInfo;

    private static string WriteEdges(DesignWriteContext context, Edges value) =>
        $"(global::SoloUI.Edges){CodeWriters.WholeNumber(context, (int)value)}";

    private static string WriteSelectionBoundary(DesignWriteContext context, TextSelectionBoundary value) =>
        $"global::SoloUI.TextSelectionBoundary.{value}";

    private bool ReadNameDeclaration(out string value)
    {
        value = Name;
        return _name is not null;
    }

    private static bool ReadValue<T>(T? declared, out T value) where T : struct
    {
        value = declared.GetValueOrDefault();
        return declared.HasValue;
    }

    private static bool ReadColor(Color declared, out Color value)
    {
        value = declared;
        return !declared.IsEmpty;
    }
}
