// Design: CheckBox.
// Look: ControlHeight row: an IconSize box vertically centred, then the label ItemGap after it, 13 Foreground.
//   Unchecked: 1 px Input border with Background fill. Checked: Primary fill without border and a 12 PrimaryForeground
//   check (Lucide check, stroke 3). Mixed: the same fill with a minus. Error: the box border turns Destructive.
//   Optional state artwork uses the same slot, with Foreground for unchecked and Primary for checked by default.
//   SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
// Feel: The whole row, label included, is the click target; hover mixes the box's border or fill, pressed deepens it.
//   Space toggles. Focus ring around the row. Clicking cycles unchecked and checked; mixed is set by code, or joins
//   the cycle when the application enables three states.

using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Controls;

/// <summary>An on, off or mixed choice with a label.</summary>
public partial class CheckBox : ChoiceButton
{
    private readonly Icon _check = Lucide.Get("check");
    private readonly ValueChangeEvent<EventArgs> _checkedChanged;
    private bool? _checked = false;
    private bool? _threeState;
    private bool _declaredChecked;
    private Icon? _checkedIcon;
    private Icon? _uncheckedIcon;
    private bool _declaredCheckedIcon;
    private bool _declaredUncheckedIcon;
    private Color _checkedIconColor;
    private Color _uncheckedIconColor;

    /// <summary>Creates an unchecked choice.</summary>
    public CheckBox() => _checkedChanged = new(this);

    /// <summary>Gets declarations for the check value, cycle, state artwork and notifications.</summary>
    public static new DesignTable<CheckBox> DesignInfo { get; } =
        DesignTable.Extend<CheckBox>(ChoiceButton.DesignInfo, static () => new CheckBox())
            .Value(nameof(IsChecked), static box => box.IsChecked, static (box, value) => box.IsChecked = value,
                static (CheckBox box, out bool? value) => box.ReadChecked(out value),
                static box => box.AssignChecked(false, declared: false),
                static (context, value) => value is bool state ? CodeWriters.Boolean(context, state) : "null")
            .Value(nameof(ThreeState), static box => box.ThreeState, static (box, value) => box.ThreeState = value,
                static (CheckBox box, out bool value) => box.ReadThreeState(out value),
                static box => box.AssignThreeState(null), CodeWriters.Boolean)
            .Value(nameof(CheckedIcon), static box => box.CheckedIcon, static (box, value) => box.CheckedIcon = value,
                static (CheckBox box, out Icon? value) => box.ReadCheckedIcon(out value),
                static box => box.AssignIcon(ref box._checkedIcon, ref box._declaredCheckedIcon, null, declared: false),
                CodeWriters.WriteIcon)
            .Value(nameof(UncheckedIcon), static box => box.UncheckedIcon, static (box, value) => box.UncheckedIcon = value,
                static (CheckBox box, out Icon? value) => box.ReadUncheckedIcon(out value),
                static box => box.AssignIcon(ref box._uncheckedIcon, ref box._declaredUncheckedIcon, null, declared: false),
                CodeWriters.WriteIcon)
            .Value(nameof(CheckedIconColor), static box => box.CheckedIconColor, static (box, value) => box.CheckedIconColor = value,
                static (CheckBox box, out Color value) => !(value = box._checkedIconColor).IsEmpty,
                static box => box.CheckedIconColor = Color.Empty, CodeWriters.Color)
            .Value(nameof(UncheckedIconColor), static box => box.UncheckedIconColor,
                static (box, value) => box.UncheckedIconColor = value,
                static (CheckBox box, out Color value) => !(value = box._uncheckedIconColor).IsEmpty,
                static box => box.UncheckedIconColor = Color.Empty, CodeWriters.Color)
            .Event<EventArgs>(nameof(CheckedChanged), static (box, handler) => box.CheckedChanged += handler,
                static (box, handler) => box.CheckedChanged -= handler, isDefault: true)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the check value. Null means mixed.</summary>
    public bool? IsChecked { get => _checked; set => AssignChecked(value, declared: true); }

    /// <summary>Gets or sets whether a user activation can select the mixed state.</summary>
    public bool ThreeState { get => _threeState ?? false; set => AssignThreeState(value); }

    /// <summary>Gets or sets optional artwork replacing the checked indicator. Null uses the standard check.</summary>
    public Icon? CheckedIcon
    {
        get => _checkedIcon;
        set => AssignIcon(ref _checkedIcon, ref _declaredCheckedIcon, value, declared: true);
    }

    /// <summary>Gets or sets optional artwork replacing the unchecked indicator. Null uses the standard box.</summary>
    public Icon? UncheckedIcon
    {
        get => _uncheckedIcon;
        set => AssignIcon(ref _uncheckedIcon, ref _declaredUncheckedIcon, value, declared: true);
    }

    /// <summary>Gets or sets the checked artwork tint. Assign <see cref="Color.Empty"/> to use the effective Primary color.</summary>
    public Color CheckedIconColor
    {
        get => _checkedIconColor.IsEmpty ? EffectiveTheme.Primary : _checkedIconColor;
        set => Set(ref _checkedIconColor, value, Affects.Paint);
    }

    /// <summary>Gets or sets the unchecked artwork tint. Assign <see cref="Color.Empty"/> to use <see cref="Control.ForeColor"/>.</summary>
    public Color UncheckedIconColor
    {
        get => _uncheckedIconColor.IsEmpty ? ForeColor : _uncheckedIconColor;
        set => Set(ref _uncheckedIconColor, value, Affects.Paint);
    }

    /// <summary>Occurs when the check value changes.</summary>
    public event UIHandler<EventArgs>? CheckedChanged
    {
        add => _checkedChanged.Add(value);
        remove => _checkedChanged.Remove(value);
    }

    /// <inheritdoc/>
    protected override ValueTask ActivateChoice()
    {
        IsChecked = _checked switch { false => true, true when ThreeState => null, _ => false };
        return default;
    }

    private protected override void PrepareIndicator(ref Visuals.PreparedPrimitives.Commands commands, in PaintContext context,
        RectangleF bounds)
    {
        var theme = context.Theme;
        float side = Math.Min(Math.Min(bounds.Width, bounds.Height), theme.Metrics.IconSize);
        if (side <= 0) { return; }
        var box = new RectangleF((bounds.Width - side) / 2, (bounds.Height - side) / 2, side, side);
        Icon? icon = _checked switch { true => _checkedIcon, false => _uncheckedIcon, _ => null };
        if (icon is not null)
        {
            PrepareArtwork(ref commands, context, box, icon, _checked == true ? CheckedIconColor : UncheckedIconColor);
            return;
        }
        commands.Box(box, context.StateColor(_checked == false ? theme.Background : theme.Primary));
        if (ErrorText.Length != 0 || _checked == false)
        {
            var border = ErrorText.Length != 0 ? theme.Destructive : theme.Input;
            commands.Outline(box, context.StateColor(border), theme.Metrics.BorderWidth);
        }

        var color = context.StateTextColor(theme.PrimaryForeground);
        if (_checked == true && side > 4)
        {
            commands.Artwork(RectangleF.Inflate(box, -2, -2), color, _check);
        }
        else if (_checked is null)
        {
            commands.Box(new(box.X + 3, box.Y + (side / 2) - 1, Math.Max(0, side - 6), 2), color);
        }
    }

    private void PrepareArtwork(ref Visuals.PreparedPrimitives.Commands commands, in PaintContext context, RectangleF box,
        Icon icon, Color color)
    {
        var theme = context.Theme;
        float scale = context.Canvas.Scale;
        float border = Math.Min(Math.Max(1, LayoutRounding.PhysicalEdge(theme.Metrics.BorderWidth, scale)) / scale, box.Width / 4);
        if (context.State is VisualState.Hovered or VisualState.Pressed)
        {
            commands.Box(box, context.StateColor(theme.Background));
        }
        commands.Artwork(RectangleF.Inflate(box, -border, -border), ResolveArtworkTint(theme, color, context.State), icon);
        if (ErrorText.Length != 0)
        {
            commands.Outline(box, context.StateColor(theme.Destructive), border);
        }
        else if (context.State == VisualState.Disabled)
        {
            commands.Outline(box, context.StateTextColor(theme.Foreground), border);
        }
    }

    // The state mix applies to currentColor while the authored alpha still controls its coverage.
    internal static Color ResolveArtworkTint(Theme theme, Color color, VisualState state) =>
        Color.FromArgb(color.A, theme.StateColor(color, state));

    private void AssignIcon(ref Icon? storage, ref bool declaration, Icon? icon, bool declared)
    {
        VerifyMutable();
        declaration = declared;
        Set(ref storage, icon, Affects.Paint);
    }

    private void AssignChecked(bool? value, bool declared)
    {
        VerifyMutable();
        bool declarationChanged = _declaredChecked != declared;
        _declaredChecked = declared;
        bool changed = Set(ref _checked, value, Affects.Paint);
        if (changed || declarationChanged) { NotifyDesignCheckBoxState(); }
        if (changed) { _checkedChanged.Raise(EventArgs.Empty); }
    }

    private void AssignThreeState(bool? value)
    {
        if (Set(ref _threeState, value, Affects.None)) { NotifyDesignCheckBoxState(); }
    }

    private void NotifyDesignCheckBoxState() => Window?.ActiveDesignSurface?.CheckBoxStateChanged?.Invoke(this);

    private bool ReadChecked(out bool? value) { value = _checked; return _declaredChecked; }
    private bool ReadThreeState(out bool value) { value = ThreeState; return _threeState.HasValue; }
    private bool ReadCheckedIcon(out Icon? value) { value = _checkedIcon; return _declaredCheckedIcon; }
    private bool ReadUncheckedIcon(out Icon? value) { value = _uncheckedIcon; return _declaredUncheckedIcon; }
}

