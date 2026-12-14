using System.Drawing;
using SoloUI.Text;
using SoloUI.Visuals;

namespace SoloUI.Controls;

/// <summary>A choice input with the standard field validation presentation.</summary>
public abstract class ChoiceControl : Control
{
    private readonly ErrorLabel _message = new();
    private string? _errorText;
    private RectangleF _choiceBounds;

    /// <summary>Creates a choice input with a private validation message.</summary>
    protected ChoiceControl()
    {
        AddPart(_message, above: true);
        _message.Visible = false;
        Composition.Add(new ChoiceVisual(this), CompositionLayer.Content);
    }

    /// <summary>Gets the shared editable validation declaration.</summary>
    public static new DesignTable<ChoiceControl> DesignInfo { get; } =
        DesignTable.Extend<ChoiceControl>(Control.DesignInfo, factory: null)
            .Value(nameof(ErrorText), static owner => owner.ErrorText, static (owner, value) => owner.ErrorText = value,
                static (ChoiceControl owner, out string value) => owner.ReadError(out value),
                static owner => owner.SetError(null), CodeWriters.StringLiteral)
            .Build();

    internal static DesignMember ErrorTextMember { get; } =
        DesignInfo.Members.Single(static member => member.Name == nameof(ErrorText));

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets a validation message shown below the input.</summary>
    public string ErrorText
    {
        get => _errorText ?? string.Empty;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            SetError(value);
        }
    }

    /// <inheritdoc/>
    protected override bool DefaultFocusable => true;

    /// <inheritdoc/>
    protected override bool DefaultTabStop => true;

    /// <summary>Gets the arranged choice rectangle, above any validation message.</summary>
    protected RectangleF ChoiceBounds => _choiceBounds;

    /// <summary>Measures the input before its validation message is added.</summary>
    protected abstract SizeF MeasureChoice(SizeF available);

    private protected virtual void PrepareChoice(ref PreparedPrimitives.Commands commands, in PaintContext context, RectangleF bounds) { }

    /// <inheritdoc/>
    protected sealed override SizeF MeasureCore(SizeF available)
    {
        var choice = MeasureChoice(available);
        var message = _message.Measure(available);
        return new SizeF(Math.Max(choice.Width, message.Width),
            choice.Height + (_message.Visible ? message.Height + EffectiveTheme.Metrics.SpacingUnit : 0));
    }

    /// <inheritdoc/>
    protected sealed override void ArrangeCore(SizeF size)
    {
        _choiceBounds = ChoicePaintBounds(size);
        float top = _choiceBounds.Height + EffectiveTheme.Metrics.SpacingUnit;
        _message.ArrangeExact(_message.Visible
            ? new RectangleF(0, top, size.Width, Math.Max(0, size.Height - top)) : RectangleF.Empty);
    }

    private protected RectangleF ChoicePaintBounds(SizeF size) =>
        new(0, 0, size.Width, Math.Min(size.Height, MeasureChoice(size).Height));

    internal bool CanProjectChoice => ErrorText.Length == 0 &&
        (GetType() == typeof(CheckBox) || GetType() == typeof(RadioButton) || GetType() == typeof(Toggle)) &&
        CompositionIfAny?.Parts.Count(entry => entry.Part is VisualPart) == 1;

    internal SizeF MeasureChoiceResize(SizeF available) => MeasureChoice(available);

    internal void PaintChoiceResize(in PaintContext context, SizeF size)
    {
        PaintFrameBackground(context, new(PointF.Empty, size));
        PaintChoice(context, ChoicePaintBounds(size));
    }

    private void PaintChoice(in PaintContext context, RectangleF bounds)
    {
        PreparedPrimitives.Commands commands = default;
        PrepareChoice(ref commands, context, bounds);
        commands.Paint(context);
    }

    private void SetError(string? value)
    {
        if (Set(ref _errorText, value, Affects.Measure | Affects.Paint))
        {
            _message.Text = ErrorText;
            _message.Visible = ErrorText.Length != 0;
            Window?.ActiveDesignSurface?.ChoiceErrorTextChanged?.Invoke(this);
        }
    }

    private bool ReadError(out string value)
    {
        value = ErrorText;
        return _errorText is not null;
    }

    private sealed class ChoiceVisual(ChoiceControl choice) : VisualPart(typeof(ChoiceVisual))
    {
        public override SizeF Measure(SizeF available) => SizeF.Empty;
        public override void Arrange(RectangleF bounds) { }
        public override void Paint(in PaintContext context) => choice.PaintChoice(context, choice._choiceBounds);
    }

    private sealed class ErrorLabel : Label
    {
        internal ErrorLabel()
        {
            TextSelectable = false;
            Padding = Thickness.Zero;
            Wrapping = TextWrapping.Wrap;
        }

        protected override Color DefaultForeColor(Theme theme) => theme.Destructive;
        protected override Font? DefaultFont(Theme theme) => theme.SmallFont;
    }
}
