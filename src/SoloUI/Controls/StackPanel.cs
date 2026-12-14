using System.Drawing;

namespace SoloUI.Controls;

// Design: StackPanel.
// Look: Invisible: children in a row or column with Spacing between them, no separators. SPECIFICATION.md wins on any
//   conflict; sizes are logical units, colours are theme roles.
/// <summary>A container that places its children in a row or a column with spacing between them.</summary>
/// <remarks>
/// Each child gets its desired size along the stack's direction and the full room across it, where it sits by its own
/// alignment, or by <see cref="CrossAlignment"/> when that is set, such as centring a column of controls. Invisible children
/// take no room and no spacing.
/// </remarks>
public partial class StackPanel : Control
{
    private readonly ControlCollection _controls;
    private Orientation _orientation = Orientation.Vertical;
    private float? _spacing;
    private Alignment? _crossAlignment;
    private bool _widthDependentChildren;

    internal int CrossAlignmentRevision { get; private set; }

    /// <summary>Creates an empty vertical stack.</summary>
    public StackPanel() => _controls = new ControlCollection(this);

    /// <summary>Gets the stack's children, in order.</summary>
    /// <remarks>Assign a collection expression in an object initializer to add several children at once.</remarks>
    public ControlCollection Controls
    {
        get => _controls;
        init => _controls.MoveFrom(value);
    }


    /// <summary>Gets the design declarations for this control's content.</summary>
    public static new DesignTable<StackPanel> DesignInfo { get; } = DesignTable.Extend<StackPanel>(
            Control.DesignInfo, static () => new StackPanel())
        .Collection<Control>(nameof(Controls), static control => control.Controls,
            static (owner, index, item) => owner.Controls.Insert(index, item),
            static (owner, index) => owner.Controls.RemoveAt(index))
        .Value(nameof(Orientation), static panel => panel.Orientation, static (panel, value) => panel.Orientation = value,
            static (StackPanel panel, out Orientation value) => (value = panel._orientation) != Orientation.Vertical,
            static panel => panel.Orientation = Orientation.Vertical, static (_, value) => $"global::SoloUI.Orientation.{value}")
        .Value(nameof(Spacing), static panel => panel.Spacing, static (panel, value) => panel.Spacing = value,
            static (StackPanel panel, out float? value) => (value = panel._spacing).HasValue,
            static panel => panel.Spacing = null,
            static (context, value) => value is { } spacing ? CodeWriters.Number(context, spacing) : "null")
        .Value(nameof(CrossAlignment), static panel => panel.CrossAlignment, static (panel, value) => panel.CrossAlignment = value,
            static (StackPanel panel, out Alignment? value) => (value = panel._crossAlignment).HasValue,
            static panel => panel.CrossAlignment = null,
            static (_, value) => value is { } alignment ? $"global::SoloUI.Alignment.{alignment}" : "null")
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets whether this is a plain StackPanel, which paints nothing but its background.</summary>
    internal override bool IsPlainPainter => GetType() == typeof(StackPanel);

    /// <summary>Gets or sets the direction children are placed in. Vertical by default.</summary>
    public Orientation Orientation
    {
        get => _orientation;
        set
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown orientation.");
            }

            Set(ref _orientation, value, Affects.Measure | Affects.Paint);
        }
    }

    /// <summary>Gets or sets the space between children in logical units; <see langword="null"/> uses the theme spacing unit.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a negative or non-finite value.</exception>
    public float? Spacing
    {
        get => _spacing;
        set
        {
            if (value is { } spacing && !(spacing >= 0 && float.IsFinite(spacing)))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Spacing must be finite and not negative.");
            }

            Set(ref _spacing, value, Affects.Measure | Affects.Paint);
        }
    }

    /// <summary>Gets or sets the alignment of every child across the stack; <see langword="null"/> keeps each child's own.</summary>
    public Alignment? CrossAlignment
    {
        get => _crossAlignment;
        set
        {
            if (value is { } alignment && !Enum.IsDefined(alignment))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown alignment.");
            }

            if (Set(ref _crossAlignment, value, Affects.Measure | Affects.Paint))
            {
                CrossAlignmentRevision++;
                Window?.ActiveDesignSurface?.StackCrossAlignmentChanged?.Invoke(this);
            }
        }
    }

    /// <summary>Measures the children: their sizes along the stack plus spacing, and the largest across it.</summary>
    /// <param name="available">The room for content and padding.</param>
    /// <returns>The content size plus padding.</returns>
    protected override SizeF MeasureCore(SizeF available)
    {
        var pass = new LiveStackLayout();
        return MeasureStack(available, ref pass, out _widthDependentChildren);
    }

    internal override bool HasWidthDependentHeight => _widthDependentChildren;

    internal override float HeightForArrangedWidth(float width, float measuredHeight) =>
        HeightForStackWidth(width, SettledAlignedHeight);

    internal float HeightForStackWidth(float width, ReadAlignedHeight aligned)
    {
        var padding = Padding;
        float column = Math.Max(0, width - padding.Horizontal);
        double height = 0;
        int visible = 0;
        foreach (var child in PublicChildren)
        {
            if (!child.Visible) { continue; }
            height += aligned(child, padding.Left, column, _crossAlignment);
            visible++;
        }

        height += padding.Vertical + (double)EffectiveSpacing * Math.Max(0, visible - 1);
        return ProjectedDesiredSize(new SizeF(width, (float)Math.Min(float.MaxValue, height))).Height;
    }

    /// <summary>Places the children one after another along the stack.</summary>
    /// <param name="size">The stack's size.</param>
    protected override void ArrangeCore(SizeF size)
    {
        var pass = new LiveStackLayout();
        ArrangeStack(size, ref pass);
    }

    internal Rectangle? ProjectToolboxAppend(Control sample, SizeF size)
    {
        if (GetType() != typeof(StackPanel) || !HasExplicitSize || IsLayoutDirty || IsMeasureDirty) { return null; }

        var padding = Padding;
        var inner = padding.Inset(LocalBounds.Size);
        bool vertical = _orientation == Orientation.Vertical;
        double position = vertical ? padding.Top : padding.Left;
        foreach (var sibling in PublicChildren)
        {
            if (!sibling.Visible) { continue; }
            if (sibling.IsMeasureDirty) { return null; }
            var desired = sibling.DesiredSize;
            float siblingLength = vertical ? sibling.HeightForAlignedWidth(padding.Left, inner.Width, desired, _crossAlignment)
                : desired.Width;
            position += siblingLength + (double)EffectiveSpacing;
        }

        using var appearance = new ToolboxAppearanceScope(sample, this);
        var margin = sample.Margin;
        float scale = Surface?.Scale ?? 1;
        float offset = (float)Math.Min(float.MaxValue, position);
        float along = vertical ? LayoutRounding.CeilingSize(size.Height, scale) + margin.Vertical
            : LayoutRounding.CeilingSize(size.Width, scale) + margin.Horizontal;
        var slot = vertical ? new RectangleF(padding.Left, offset, inner.Width, along)
            : new RectangleF(offset, padding.Top, along, inner.Height);
        return ProjectFixedToolboxChild(sample, slot, size, vertical ? _crossAlignment : null, vertical ? null : _crossAlignment);
    }

    internal SizeF ReadToolboxAppendOffer() =>
        ReadChildOffer(Padding.Inset(SettledMeasureRoom), _orientation == Orientation.Vertical);

    private static SizeF ReadChildOffer(SizeF inner, bool vertical) =>
        vertical ? new(inner.Width, float.PositiveInfinity) : new(float.PositiveInfinity, inner.Height);

    internal float EffectiveSpacing => _spacing ?? EffectiveTheme.Metrics.SpacingUnit;
}
