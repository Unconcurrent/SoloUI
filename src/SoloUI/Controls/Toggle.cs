// Design: Toggle.
// Look: A 32 by 18 track then the label ItemGap after it, row ControlHeight high. Off: 1 px Input border, no fill, a
//   12 square MutedForeground thumb 2 from the start edge. On: Primary fill without border, a 12 PrimaryForeground
//   thumb 3 from the end edge. Square thumb, no radius. SPECIFICATION.md wins on any conflict; sizes are logical
//   units, colours are theme roles.
// Feel: Click or Space flips it with no sliding motion; hover and pressed mix the track.

using System.Drawing;

namespace SoloUI.Controls;

/// <summary>An on-off switch with a label.</summary>
public partial class Toggle : ChoiceButton
{
    private readonly ValueChangeEvent<EventArgs> _changed;
    private bool? _isOn;
    internal long DesignStateRevision { get; private set; }

    /// <summary>Creates an off switch.</summary>
    public Toggle() => _changed = new(this);

    /// <summary>Gets the state and its change event for design.</summary>
    public static new DesignTable<Toggle> DesignInfo { get; } =
        DesignTable.Extend<Toggle>(ChoiceButton.DesignInfo, static () => new Toggle())
            .Value(nameof(IsOn), static toggle => toggle.IsOn, static (toggle, value) => toggle.IsOn = value,
                static (Toggle toggle, out bool value) => toggle.ReadState(out value),
                static toggle => toggle.Assign(null), CodeWriters.Boolean)
            .Event<EventArgs>(nameof(IsOnChanged), static (toggle, handler) => toggle.IsOnChanged += handler,
                static (toggle, handler) => toggle.IsOnChanged -= handler, isDefault: true)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets whether the switch is on.</summary>
    public bool IsOn { get => _isOn ?? false; set => Assign(value); }

    /// <summary>Occurs when the effective on-off value changes.</summary>
    public event UIHandler<EventArgs>? IsOnChanged { add => _changed.Add(value); remove => _changed.Remove(value); }

    /// <inheritdoc/>
    protected override ValueTask ActivateChoice()
    {
        IsOn = !IsOn;
        return default;
    }

    /// <inheritdoc/>
    protected override float IndicatorWidth(ThemeMetrics metrics) => 32;

    private protected override void PrepareIndicator(ref Visuals.PreparedPrimitives.Commands commands, in PaintContext context,
        RectangleF bounds)
    {
        var theme = context.Theme;
        var track = new RectangleF(0, (bounds.Height - 18) / 2, bounds.Width, 18);
        commands.Box(track, context.StateColor(IsOn ? theme.Primary : theme.Background));
        if (!IsOn || ErrorText.Length != 0)
        {
            var border = ErrorText.Length != 0 ? theme.Destructive : theme.Input;
            commands.Outline(track, context.StateColor(border), theme.Metrics.BorderWidth);
        }

        var thumb = new RectangleF(IsOn ? Math.Max(0, track.Width - 15) : 2, track.Y + 3, Math.Min(12, track.Width), 12);
        commands.Box(thumb, context.StateTextColor(IsOn ? theme.PrimaryForeground : theme.MutedForeground));
    }

    private void Assign(bool? value)
    {
        bool previous = IsOn;
        if (Set(ref _isOn, value, Affects.Paint))
        {
            DesignStateRevision++;
            if (previous != IsOn) { _changed.Raise(EventArgs.Empty); }
            Window?.ActiveDesignSurface?.ToggleStateChanged?.Invoke(this);
        }
    }

    private bool ReadState(out bool value) { value = IsOn; return _isOn.HasValue; }
}

