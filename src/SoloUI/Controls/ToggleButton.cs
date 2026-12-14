// Design: ToggleButton.
// Look: Button metrics, Ghost by default. Checked fills Secondary with SecondaryForeground; Checked with another style
//   keeps that style's fill and adds a 1 px Ring border inside. SPECIFICATION.md wins on any conflict; sizes are
//   logical units, colours are theme roles.
// Feel: Each click flips Checked; hover and pressed mix from the current fill.

using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

/// <summary>A button that retains an on-off choice between activations.</summary>
public partial class ToggleButton : Button
{
    private bool? _checked;
    internal long DesignStateRevision { get; private set; }
    private readonly ValueChangeEvent<EventArgs> _checkedChanged;

    /// <summary>Creates a released toggle button.</summary>
    public ToggleButton() : base(typeof(ToggleButton), typeof(ToggleButton)) => _checkedChanged = new(this);

    /// <summary>Gets the checked declaration and its change event.</summary>
    public static new DesignTable<ToggleButton> DesignInfo { get; } =
        DesignTable.Extend<ToggleButton>(Button.DesignInfo, static () => new ToggleButton())
            .Value(nameof(Checked), static button => button.Checked, static (button, value) => button.Checked = value,
                static (ToggleButton button, out bool value) => button.ReadChecked(out value),
                static button => button.Assign(null), CodeWriters.Boolean)
            .Event<EventArgs>(nameof(CheckedChanged), static (button, handler) => button.CheckedChanged += handler,
                static (button, handler) => button.CheckedChanged -= handler, isDefault: false)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets whether the button is latched.</summary>
    public bool Checked { get => _checked ?? false; set => Assign(value); }

    /// <summary>Occurs when the effective latch changes.</summary>
    public event UIHandler<EventArgs>? CheckedChanged { add => _checkedChanged.Add(value); remove => _checkedChanged.Remove(value); }

    /// <inheritdoc/>
    protected override ButtonStyle DefaultStyle => ButtonStyle.Ghost;

    /// <inheritdoc/>
    protected override Color DefaultBackColor(Theme theme) =>
        Checked && Style == ButtonStyle.Ghost ? theme.Secondary : base.DefaultBackColor(theme);

    /// <inheritdoc/>
    protected override Color DefaultForeColor(Theme theme) =>
        Checked && Style == ButtonStyle.Ghost ? theme.SecondaryForeground : base.DefaultForeColor(theme);

    internal void PaintToolboxButton(in PaintContext context, Control destination, RectangleF bounds)
    {
        if (context.Canvas.Text is not { } renderer) { return; }
        using var appearance = new ToolboxAppearanceScope(this, destination);
        using var clip = context.Canvas.ClipAt(bounds);
        var projected = new PaintContext(context.Canvas, context.Damage, destination.EffectiveTheme, VisualState.Default, Font);
        PaintDesignMove(projected, renderer, new(PointF.Empty, bounds.Size));
    }

    /// <inheritdoc/>
    protected override ValueTask OnClick(ActivationEventArgs e)
    {
        Checked = !Checked;
        return base.OnClick(e);
    }

    private void Assign(bool? value)
    {
        bool previous = Checked;
        if (Set(ref _checked, value, Affects.Paint | Affects.Inherited))
        {
            DesignStateRevision++;
            if (previous != Checked) { _checkedChanged.Raise(EventArgs.Empty); }
            Window?.ActiveDesignSurface?.ToggleStateChanged?.Invoke(this);
        }
    }

    private bool ReadChecked(out bool value) { value = Checked; return _checked.HasValue; }
}

