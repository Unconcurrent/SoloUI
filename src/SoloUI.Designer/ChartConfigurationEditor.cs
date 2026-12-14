using System.Globalization;
using SoloUI.Controls;
using SoloUI.Text;
using Configuration = (SoloUI.Controls.ChartPlot Plot, SoloUI.Controls.ChartOptions Options);

namespace SoloUI.Designer;

internal sealed class ChartConfigurationEditor(
    ComboBox plotChoice, TextBox domainMinimum, TextBox domainMaximum, NumericBox valueMinimum, NumericBox valueMaximum,
    Label noAxes, Label feedback)
    : ICellEditor<Configuration>, IInspectorDraft<Configuration>
{
    private static readonly CultureInfo _culture = CultureInfo.InvariantCulture;
    private Configuration _value = (ChartPlot.Empty, new());
    private Draft _accepted;

    internal static CellEditorBinding<Configuration> Create()
    {
        var plot = new ComboBox
        {
            Name = "ChartPlotDraft",
            Items = ["Keep current plot", "New empty numeric plot", "New empty calendar plot", "New empty pie"],
            SelectedIndex = 0,
        };
        var minDomain = RangeField("ChartDomainMinimum", "Domain minimum");
        var maxDomain = RangeField("ChartDomainMaximum", "Domain maximum");
        var minValue = NumericRangeField("ChartValueMinimum", "Value minimum");
        var maxValue = NumericRangeField("ChartValueMaximum", "Value maximum");
        var noAxes = new Label { Name = "ChartNoAxes", Text = "Circular plots have no axes.", Visible = false };
        var feedback = new Label { Name = "ChartConfigurationFeedback", Wrapping = TextWrapping.Wrap, Visible = false };
        var editor = new ChartConfigurationEditor(plot, minDomain, maxDomain, minValue, maxValue, noAxes, feedback);
        plot.SelectionChanged += (_, _) =>
        {
            editor.UpdateAxes();
            return default;
        };
        return new(new StackPanel
        {
            Controls = [plot, minDomain, maxDomain, minValue, maxValue, noAxes, feedback],
        }, editor);
    }

    private static TextBox RangeField(string name, string label) => new() { Name = name, Placeholder = label + " (blank for automatic)" };

    private static NumericBox NumericRangeField(string name, string label) =>
        new(StepRange) { Name = name, Placeholder = label + " (automatic)" };

    private static void StepRange(NumericBox input, int steps)
    {
        double value = 0;
        if (input.Text.Length != 0)
        {
            if (!TryCoordinate(input.Text, ChartDomainKind.Numeric, out var coordinate))
            {
                input.ErrorText = "Enter a finite axis value.";
                return;
            }
            value = coordinate.Number.GetValueOrDefault();
        }
        input.Text = Math.Clamp(value + steps, -double.MaxValue, double.MaxValue).ToString("R", _culture);
        input.ErrorText = string.Empty;
    }
    public Configuration Value
    {
        get => _value;
        set
        {
            _value = value;
            Cancel();
        }
    }

    public string ErrorText
    {
        get => feedback.Text;
        set
        {
            feedback.Text = value;
            feedback.Visible = value.Length != 0;
        }
    }

    public bool IsBusy => false;
    internal bool IsDirty => ReadDraft() != _accepted;

    internal void Rebase(Configuration basis)
    {
        _value = basis;
        UpdateAxes();
    }

    public ValueTask<Result<Configuration, Exception>> CommitAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new(new Result<Configuration, Exception>(new OperationCanceledException(cancellationToken)));
        }
        return new(ReadProposal());
    }

    internal Result<Configuration, Exception> ReadProposal()
    {
        try
        {
            bool replacePlot = ReplacesPlot;
            var plot = replacePlot ? DraftPlot() : _value.Plot;
            if (!replacePlot && plot.Domain is null && IsDirty)
            {
                return new(new ArgumentException(
                    "The current plot has no axes. Choose a Cartesian plot to apply the draft ranges, or Cancel to discard them."));
            }
            var options = _value.Options;
            var domainAxis = replacePlot ? options.DomainAxis with { Format = null } : options.DomainAxis;
            if (plot.Domain is { } domain)
            {
                var domainRange = ParseRange(domainMinimum.Text, domainMaximum.Text, domain.Kind);
                var valueRange = ParseRange(valueMinimum.Text, valueMaximum.Text, ChartDomainKind.Numeric);
                options = options with
                {
                    DomainAxis = domainAxis with { Range = domainRange },
                    ValueAxis = options.ValueAxis with { Range = valueRange },
                };
            }
            else
            {
                options = options with
                {
                    DomainAxis = domainAxis with { Range = null },
                    ValueAxis = options.ValueAxis with { Range = null },
                };
            }
            return new((plot, options.Validate(plot)));
        }
        catch (Exception error) when (error is FormatException or ArgumentException)
        {
            return new(error);
        }
    }

    void IInspectorDraft<Configuration>.Accept(Configuration value) => Value = value;

    internal void AcceptLive(Configuration value)
    {
        if (ReplacesPlot && value.Plot.Domain is null)
        {
            WriteRange(null, domainMinimum, domainMaximum);
            WriteRange(null, valueMinimum, valueMaximum);
        }
        _value = value;
        _accepted = ReadDraft();
        ErrorText = string.Empty;
        UpdateAxes();
    }

    public void Cancel()
    {
        plotChoice.SelectedIndex = 0;
        WriteRange(_value.Options.DomainAxis.Range, domainMinimum, domainMaximum);
        WriteRange(_value.Options.ValueAxis.Range, valueMinimum, valueMaximum);
        _accepted = ReadDraft();
        ErrorText = string.Empty;
        UpdateAxes();
    }

    private Draft ReadDraft() => new(plotChoice.SelectedIndex,
        domainMinimum.Text, domainMaximum.Text, valueMinimum.Text, valueMaximum.Text);

    private bool ReplacesPlot => plotChoice.SelectedIndex != 0 && plotChoice.SelectedIndex != _accepted.Plot;

    private void UpdateAxes()
    {
        bool hasAxes = ReplacesPlot ? plotChoice.SelectedIndex is 1 or 2 : _value.Plot.Domain is not null;
        domainMinimum.Visible = domainMaximum.Visible = valueMinimum.Visible = valueMaximum.Visible = hasAxes;
        noAxes.Visible = !hasAxes;
    }

    private ChartPlot DraftPlot() => plotChoice.SelectedIndex switch
    {
        1 => ChartPlot.Empty,
        2 => ChartPlot.Cartesian(ChartDomain.Calendar(), []),
        3 => ChartPlot.Circular([]),
        _ => _value.Plot,
    };

    private static ChartAxisRange? ParseRange(string first, string last, ChartDomainKind kind)
    {
        if (first.Length == 0 && last.Length == 0) { return null; }
        if (first.Length > 0 && last.Length > 0 && TryCoordinate(first, kind, out var minimum)
            && TryCoordinate(last, kind, out var maximum))
        {
            return new(minimum, maximum);
        }
        throw new FormatException("Enter two numeric values, ISO 8601 dates with a time zone, or category keys matching the axis.");
    }

    private static bool TryCoordinate(string text, ChartDomainKind kind, out ChartCoordinate coordinate)
    {
        switch (kind)
        {
            case ChartDomainKind.Calendar when DateTimeOffset.TryParseExact(
                text, ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd"], _culture, DateTimeStyles.AssumeUniversal, out var instant):
                coordinate = new(instant);
                return true;
            case ChartDomainKind.Numeric when !text.Contains('\0', StringComparison.Ordinal) &&
                double.TryParse(text, NumberStyles.Float, _culture, out var number)
                && double.IsFinite(number):
                coordinate = new(number);
                return true;
            case ChartDomainKind.Category:
                coordinate = new(text);
                return true;
            default:
                coordinate = default;
                return false;
        }
    }

    private static void WriteRange(ChartAxisRange? range, TextField minimum, TextField maximum)
    {
        minimum.Text = range is { } from ? Format(from.Minimum) : string.Empty;
        maximum.Text = range is { } to ? Format(to.Maximum) : string.Empty;
    }

    private static string Format(ChartCoordinate value) => value.Kind switch
    {
        ChartDomainKind.Calendar => value.Instant.GetValueOrDefault().ToString("O", _culture),
        ChartDomainKind.Numeric => value.Number.GetValueOrDefault().ToString("R", _culture),
        _ => value.CategoryKey ?? string.Empty,
    };

    private readonly record struct Draft(int Plot, string DomainMinimum, string DomainMaximum, string ValueMinimum, string ValueMaximum);
}
