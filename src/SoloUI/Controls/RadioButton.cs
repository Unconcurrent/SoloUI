// Design: RadioButton.
// Look: ControlHeight row: an IconSize circle with a 1 px Input border and Background fill, then the label ItemGap
//   after it. Checked adds an 8 Primary dot in the centre; the circle border stays Input. The only round shape in
//   SoloUI; draw it antialiased. SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme
//   roles.
// Behaviour: Tab enters the group at the checked button, or the first; arrow keys move and check within the group,
//   wrapping. Click checks. Checking one clears the others in the same parent group.

using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

/// <summary>One option in the radio group defined by its parent.</summary>
public partial class RadioButton : ChoiceButton
{
    private readonly ValueChangeEvent<EventArgs> _changed;
    private bool? _checked;

    internal int CheckedRevision { get; private set; }

    /// <summary>Creates an unchecked option.</summary>
    public RadioButton() => _changed = new(this);

    /// <summary>Gets the radio value declaration and change event.</summary>
    public static new DesignTable<RadioButton> DesignInfo { get; } =
        DesignTable.Extend<RadioButton>(ChoiceButton.DesignInfo, static () => new RadioButton())
            .Value(nameof(IsChecked), static radio => radio.IsChecked, static (radio, value) => radio.IsChecked = value,
                static (RadioButton radio, out bool value) => radio.ReadChecked(out value),
                static radio => radio.Assign(null), CodeWriters.Boolean)
            .Event<EventArgs>(nameof(CheckedChanged), static (radio, handler) => radio.CheckedChanged += handler,
                static (radio, handler) => radio.CheckedChanged -= handler, isDefault: true)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets whether this option is checked.</summary>
    public bool IsChecked { get => _checked ?? false; set => Assign(value); }

    /// <summary>Occurs after the group's effective values have been adjusted.</summary>
    public event UIHandler<EventArgs>? CheckedChanged { add => _changed.Add(value); remove => _changed.Remove(value); }

    /// <inheritdoc/>
    protected override bool DefaultTabStop
    {
        get
        {
            if (Parent is not { } parent)
            {
                return true;
            }

            RadioButton? first = null;
            foreach (var child in parent.Children)
            {
                if (child is RadioButton radio && radio.IsEnabledInTree && radio.IsVisibleInTree)
                {
                    if (radio.IsChecked)
                    {
                        return radio == this;
                    }
                    first ??= radio;
                }
            }

            return first == this;
        }
    }

    /// <inheritdoc/>
    protected override ValueTask ActivateChoice()
    {
        IsChecked = true;
        return default;
    }

    private protected override void ReconcileAdoptedState()
    {
        base.ReconcileAdoptedState();
        if (IsChecked)
        {
            Assign(true);
        }
    }

    /// <inheritdoc/>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        if (e.Modifiers == KeyModifiers.None && e.Key is Key.Left or Key.Right or Key.Up or Key.Down && Parent is { } parent)
        {
            var options = new List<RadioButton>();
            foreach (var child in parent.Children)
            {
                if (child is RadioButton { CanHoldFocus: true } radio) { options.Add(radio); }
            }

            if (options.IndexOf(this) is var index && index >= 0)
            {
                int direction = e.Key is Key.Left or Key.Up ? -1 : 1;
                var next = options[(index + direction + options.Count) % options.Count];
                next.IsChecked = true;
                _ = next.Focus();
                e.Handled = true;
            }
        }

        return base.OnKeyDown(e);
    }

    private protected override void PrepareIndicator(ref Visuals.PreparedPrimitives.Commands commands, in PaintContext context,
        RectangleF bounds)
    {
        var theme = context.Theme;
        float side = Math.Min(Math.Min(bounds.Width, bounds.Height), theme.Metrics.IconSize);
        if (side <= 0) { return; }

        var circle = new RectangleF(bounds.X, bounds.Y + (bounds.Height - side) / 2, side, side);
        commands.Ellipse(circle, context.StateColor(theme.Background));
        float stroke = theme.Metrics.BorderWidth;
        if (stroke > 0)
        {
            var border = context.StateColor(ErrorText.Length == 0 ? theme.Input : theme.Destructive);
            // A centered stroke needs its half-width inside the arranged outer circle.
            if (stroke >= side / 2) { commands.Ellipse(circle, border); }
            else { commands.EllipseOutline(RectangleF.Inflate(circle, -stroke / 2, -stroke / 2), border, stroke); }
        }
        if (IsChecked)
        {
            float inset = (side - Math.Min(8, side / 2)) / 2;
            commands.Ellipse(RectangleF.Inflate(circle, -inset, -inset), context.StateColor(theme.Primary));
        }
    }

    internal void PaintToolboxIndicator(in PaintContext context, Control destination, RectangleF bounds)
    {
        using var appearance = new ToolboxAppearanceScope(this, destination);
        var theme = destination.EffectiveTheme;
        var projected = new PaintContext(context.Canvas, context.Damage, theme, VisualState.Default, destination.Font);
        Visuals.PreparedPrimitives.Commands commands = default;
        PrepareIndicator(ref commands, projected, new(bounds.X, bounds.Y, Math.Min(bounds.Width, IndicatorWidth(theme.Metrics)),
            Math.Min(bounds.Height, MeasureChoice(bounds.Size).Height)));
        commands.Paint(projected);
    }

    private void Assign(bool? value)
    {
        VerifyMutable();
        var changed = new List<RadioButton>();
        if (value == true && Parent is { } parent)
        {
            foreach (var child in parent.Children)
            {
                if (child is RadioButton { IsChecked: true } radio && radio != this)
                {
                    _ = radio.SetCheckedDeclaration(false);
                    changed.Add(radio);
                }
            }
        }

        bool previous = IsChecked;
        bool declarationChanged = SetCheckedDeclaration(value);
        if (declarationChanged && previous != IsChecked)
        {
            changed.Add(this);
        }

        foreach (var item in changed) { item._changed.Raise(EventArgs.Empty); }
        foreach (var item in changed)
        {
            if (!ReferenceEquals(item, this)) { item.NotifyDesignCheckedChanged(); }
        }
        if (declarationChanged) { NotifyDesignCheckedChanged(); }
    }

    private bool SetCheckedDeclaration(bool? value)
    {
        if (!Set(ref _checked, value, Affects.Paint)) { return false; }
        CheckedRevision++;
        return true;
    }

    private void NotifyDesignCheckedChanged()
    {
        Window?.ActiveDesignSurface?.RadioCheckedChanged?.Invoke(this);
    }

    private bool ReadChecked(out bool value) { value = IsChecked; return _checked.HasValue; }
}

