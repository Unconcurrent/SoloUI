using System.Drawing;

namespace SoloUI.Controls;

// Design: Panel.
// Look: Invisible by default, with an optional explicit or themed fill, no border and no padding. SPECIFICATION.md wins on any
//   conflict; sizes are logical units, colours are theme roles.
/// <summary>A container that places its children by Dock, by Anchor or at explicit positions.</summary>
/// <remarks>
/// Docked children take space in child order, the first taking the outer edge, and Dock wins over Anchor. Anchored children
/// keep their distance to the anchored edges as the panel resizes, computed each time from their recorded placement. A
/// child added with <see cref="Add(Control, RectangleF)"/> keeps the given size on the axes it does not stretch.
/// </remarks>
public class Panel : Control
{
    private readonly ControlCollection _controls;
    private bool _useThemeBackground;
    private bool _responsiveChildren;

    /// <summary>Creates an empty panel.</summary>
    public Panel() => _controls = new ControlCollection(this);

    /// <summary>Gets the panel's children, laid out by Dock and Anchor.</summary>
    /// <remarks>Assign a collection expression in an object initializer to add several children at once.</remarks>
    public ControlCollection Controls
    {
        get => _controls;
        init => _controls.MoveFrom(value);
    }


    /// <summary>Gets or sets whether an unset background uses the effective theme's background. The default is false.</summary>
    /// <remarks>Any explicit <see cref="Control.BackColor"/> takes precedence, including a transparent color.</remarks>
    public bool UseThemeBackground
    {
        get => _useThemeBackground;
        set
        {
            if (!Set(ref _useThemeBackground, value, Affects.Paint)) { return; }
            ThemeBackgroundRevision++;
            Window?.ActiveDesignSurface?.PanelThemeBackgroundChanged?.Invoke(this);
        }
    }

    internal int ThemeBackgroundRevision { get; private set; }

    /// <summary>Gets the design declarations for this control's content.</summary>
    public static new DesignTable<Panel> DesignInfo { get; } = DesignTable.Extend<Panel>(
            Control.DesignInfo, static () => new Panel())
        .Value(nameof(UseThemeBackground), static panel => panel.UseThemeBackground,
            static (panel, value) => panel.UseThemeBackground = value,
            static (Panel panel, out bool value) => value = panel.UseThemeBackground,
            static panel => panel.UseThemeBackground = false, CodeWriters.Boolean)
        .Collection<Control>(nameof(Controls), static control => control.Controls,
            static (owner, index, item) => owner.Controls.Insert(index, item),
            static (owner, index) => owner.Controls.RemoveAt(index))
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <inheritdoc/>
    protected override Color DefaultBackColor(Theme theme) => UseThemeBackground ? theme.Background : base.DefaultBackColor(theme);

    /// <summary>Gets whether this is a plain Panel, which paints nothing but its background.</summary>
    internal override bool IsPlainPainter => GetType() == typeof(Panel);

    /// <summary>Adds <paramref name="control"/> at <paramref name="bounds"/> in the panel's content area.</summary>
    /// <param name="control">The control to add; it must not have a parent.</param>
    /// <param name="bounds">The control's position and size in logical units, without its margin.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bounds"/> is not finite or has a negative size.</exception>
    /// <exception cref="InvalidOperationException">The control already has a parent.</exception>
    public void Add(Control control, RectangleF bounds)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (!(float.IsFinite(bounds.X) && float.IsFinite(bounds.Y) && bounds.Width >= 0 && bounds.Height >= 0
            && float.IsFinite(bounds.Width) && float.IsFinite(bounds.Height)))
        {
            throw new ArgumentOutOfRangeException(nameof(bounds), bounds, "Bounds must be finite with a size that is not negative.");
        }

        // Section 12: the bounds set the control's Location and Size, the one placement authority, only for a control this
        // call adopts; a rejected add leaves the control as it was. The margin goes outside the bounds.
        var adopting = control.Parent is null;
        _controls.Add(control);
        if (adopting && control.Parent == this)
        {
            control.Location = bounds.Location;
            control.Size = bounds.Size;
        }
    }

    /// <summary>Measures the children by their Dock and Anchor.</summary>
    /// <param name="available">The room for content and padding.</param>
    /// <returns>The content size plus padding.</returns>
    protected override SizeF MeasureCore(SizeF available)
    {
        var padding = Padding;
        var room = padding.Inset(available);
        var content = DockAnchorLayout.Measure(this, room, out _responsiveChildren);
        return new SizeF(content.Width + padding.Horizontal, content.Height + padding.Vertical);
    }

    internal override bool HasWidthDependentHeight => _responsiveChildren;

    internal override float HeightForArrangedWidth(float width, float measuredHeight)
    {
        var pass = default(DockAnchorLayout.SettledMeasurePass);
        return HeightForPanelWidth(width, ref pass);
    }

    internal float HeightForPanelWidth<T>(float width, ref T pass) where T : struct, DockAnchorLayout.IMeasurePass
    {
        var padding = Padding;
        var room = padding.Inset(new SizeF(width, SettledMeasureRoom.Height));
        float height = DockAnchorLayout.Measure(this, room, ref pass).Height;
        return ProjectedDesiredSize(new SizeF(width, height + padding.Vertical)).Height;
    }

    /// <summary>Arranges the children by their Dock and Anchor.</summary>
    /// <param name="size">The panel's size.</param>
    protected override void ArrangeCore(SizeF size)
    {
        DockAnchorLayout.Arrange(this, DockContentBounds(size));
    }

    internal RectangleF DockContentBounds(SizeF size)
    {
        var padding = Padding;
        return new RectangleF(padding.Left, padding.Top, MathF.Max(0, size.Width - padding.Horizontal),
            MathF.Max(0, size.Height - padding.Vertical));
    }
}
