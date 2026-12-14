using System.Drawing;
using SoloUI.Visuals;

namespace SoloUI.Controls;

/// <summary>A labelled choice with ordinary pointer and keyboard activation.</summary>
public abstract partial class ChoiceButton : ChoiceControl
{
    private string? _text;

    /// <summary>Creates a choice that uses the common Press behavior.</summary>
    protected ChoiceButton() => _ = new Press(this, (_, _) => ActivateChoice());

    /// <summary>Gets the shared label declaration.</summary>
    public static new DesignTable<ChoiceButton> DesignInfo { get; } =
        DesignTable.Extend<ChoiceButton>(ChoiceControl.DesignInfo, factory: null)
            .Value(nameof(Text), static owner => owner.Text, static (owner, value) => owner.Text = value,
                static (ChoiceButton owner, out string value) => owner.ReadLabel(out value),
                static owner => owner.Set(ref owner._text, null, Affects.Measure | Affects.Paint), CodeWriters.StringLiteral)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the label beside the choice indicator.</summary>
    public string Text
    {
        get => _text ?? string.Empty;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            Set(ref _text, value, Affects.Measure | Affects.Paint);
        }
    }

    /// <summary>Activates the choice through its current shared gesture.</summary>
    protected abstract ValueTask ActivateChoice();

    /// <summary>Returns the side-to-side space taken by the indicator.</summary>
    protected virtual float IndicatorWidth(ThemeMetrics metrics) => metrics.IconSize;

    private protected virtual void PrepareIndicator(ref PreparedPrimitives.Commands commands, in PaintContext context,
        RectangleF bounds)
    {
    }

    /// <inheritdoc/>
    protected sealed override SizeF MeasureChoice(SizeF available)
    {
        var metrics = EffectiveTheme.Metrics;
        var label = MeasureText(Text, available);
        return new SizeF(IndicatorWidth(metrics) + (Text.Length == 0 ? 0 : metrics.ItemGap + label.Width),
            Math.Max(metrics.ControlHeight, label.Height));
    }

    private protected sealed override void PrepareChoice(ref PreparedPrimitives.Commands commands, in PaintContext context,
        RectangleF bounds)
    {
        var metrics = context.Theme.Metrics;
        var indicator = Math.Min(bounds.Width, IndicatorWidth(metrics));
        var mark = new RectangleF(0, 0, indicator, bounds.Height);
        PrepareIndicator(ref commands, context, mark);
        float left = mark.Right + metrics.ItemGap;
        var caption = new RectangleF(left, 0, Math.Max(0, bounds.Width - left), bounds.Height);
        commands.Text(caption, context.StateTextColor(ForeColor), Text, context.Font, Alignment.Start);
    }

    private bool ReadLabel(out string value)
    {
        value = Text;
        return _text is not null;
    }
}
