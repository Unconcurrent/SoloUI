// Design: Chart.
// Look: Theme background, thin grid and border, trimmed axis labels, and distinct data colors and mark patterns.
// Feel: Selection and keyboard focus follow the marks. Hover supplies a readout. The legend toggles entries.
//   Modifier-wheel zoom and
//   captured pan share a reversible viewport. SPECIFICATION.md wins on any conflict.

using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

/// <summary>Displays a keyed Cartesian or circular dataset using the shared SoloUI drawing and input contracts.</summary>
public sealed partial class Chart : ChartControl
{
    /// <summary>Creates an empty chart with default presentation.</summary>
    public Chart() { }

    /// <summary>Gets or sets the current dataset and records it as a startup declaration.</summary>
    public ChartPlot Plot
    {
        get => CurrentPlot;
        set => ApplyPlot(value, CurrentOptions, DeclaredChange.Plot);
    }

    /// <summary>Gets or sets the current presentation and records it as a startup declaration.</summary>
    public ChartOptions Options
    {
        get => CurrentOptions;
        set => ApplyPlot(CurrentPlot, value, DeclaredChange.Options);
    }

    /// <summary>Gets or atomically sets the dataset and its options as one startup declaration.</summary>
    public (ChartPlot Plot, ChartOptions Options) Configuration
    {
        get => (CurrentPlot, CurrentOptions);
        set => ApplyPlot(value.Plot, value.Options, DeclaredChange.Configuration);
    }

    /// <summary>Replaces the runtime dataset without changing the startup declaration.</summary>
    public void ReplacePlot(ChartPlot plot) => ApplyPlot(plot, CurrentOptions);

    /// <summary>Replaces the runtime dataset and presentation atomically with respect to argument validation.</summary>
    public void ReplacePlot(ChartPlot plot, ChartOptions options) => ApplyPlot(plot, options);

    /// <inheritdoc/>
    public new ChartPointKey? SelectedPoint => base.SelectedPoint;

    /// <inheritdoc/>
    public new event UIHandler<EventArgs>? SelectionChanged
    {
        add => base.SelectionChanged += value;
        remove => base.SelectionChanged -= value;
    }

    /// <inheritdoc/>
    public new event UIHandler<ChartPointEventArgs>? PointActivated
    {
        add => base.PointActivated += value;
        remove => base.PointActivated -= value;
    }

    /// <inheritdoc/>
    public new void ResetViewport() => base.ResetViewport();

    /// <inheritdoc/>
    public new void ClearSelection() => base.ClearSelection();
}

/// <summary>Shared presentation and input for the built-in chart controls.</summary>
public abstract partial class ChartControl : Control
{
    /// <summary>Gets the shared chart table for inherited control properties.</summary>
    public static new DesignTable<ChartControl> DesignInfo { get; } =
        DesignTable.Extend<ChartControl>(Control.DesignInfo, factory: null)
            .CodeOnly(nameof(SelectionChanged), "Declared by the concrete chart control.")
            .CodeOnly(nameof(PointActivated), "Declared by the concrete chart control.")
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    private readonly Presentation _presentation;
    private readonly HashSet<string> _hidden = new(StringComparer.Ordinal);
    private readonly ValueChangeEvent<EventArgs> _selectionChanged;
    private readonly UIEvent<ChartPointEventArgs> _pointActivated;
    private readonly PanBehavior _pan;
    private ChartPlot _plot = ChartPlot.Empty;
    private ChartOptions _options = ChartOptions.Default;
    private (ChartPlot Plot, ChartOptions Options)? _authored;
    private ChartViewport _viewport = ChartViewport.Full;
    private ChartPointKey? _selected;
    private ChartPointKey? _focused;
    private ChartMark? _hover;
    private PointF? _pointer;

    private protected ChartControl()
    {
        _presentation = new(this);
        _selectionChanged = new(this);
        _pointActivated = new(this);
        _pan = new(this);
        Composition.Add(new PlotVisual(this), CompositionLayer.Content);
        Composition.Add(_pan, CompositionLayer.Content);
        PointerLeave += LeavePlot;
    }

    private protected ChartPlot CurrentPlot => _plot;
    private protected ChartOptions CurrentOptions => _options;

    private protected bool ReadAuthoredConfiguration(out (ChartPlot Plot, ChartOptions Options) value)
    {
        value = _authored ?? (ChartPlot.Empty, ChartOptions.Default);
        return _authored.HasValue;
    }

    /// <summary>Restores the full automatic or authored axis ranges.</summary>
    public void ResetViewport()
    {
        VerifyMutable();
        SetViewport(ChartViewport.Full);
    }

    /// <summary>Gets the selected key, including when the selected mark is outside the viewport.</summary>
    public ChartPointKey? SelectedPoint => _selected;

    /// <summary>Occurs when the current selected point changes.</summary>
    public event UIHandler<EventArgs>? SelectionChanged
    {
        add => _selectionChanged.Add(value);
        remove => _selectionChanged.Remove(value);
    }

    /// <summary>Occurs when the user activates a visible observation.</summary>
    public event UIHandler<ChartPointEventArgs>? PointActivated
    {
        add => _pointActivated.Add(value);
        remove => _pointActivated.Remove(value);
    }

    /// <summary>Clears the current selection.</summary>
    public void ClearSelection()
    {
        VerifyMutable();
        SelectPoint(null);
    }

    /// <inheritdoc/>
    protected override bool DefaultFocusable => _options.PointInteraction;

    /// <inheritdoc/>
    protected internal override bool PaintsOwnFocusIndicator => _options.PointInteraction;

    /// <inheritdoc/>
    protected override Color DefaultBackColor(Theme theme) => theme.Background;

    /// <inheritdoc/>
    protected override Thickness DefaultPadding(ThemeMetrics metrics) => new(metrics.SpacingUnit * 2);

    /// <inheritdoc/>
    protected override SizeF MeasureCore(SizeF available) => MeasureChart(available);

    internal SizeF MeasureChart(SizeF available) => new(
        Math.Min(available.Width, 360 + Padding.Horizontal), Math.Min(available.Height, 240 + Padding.Vertical));

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size)
    {
        _presentation.Arrange(size);
        ArrangeLegendButtons();
        EnsureGeometry();
    }

    private protected void ApplyPlot(ChartPlot plot, ChartOptions options, DeclaredChange declaration = DeclaredChange.None)
    {
        VerifyMutable();
        ArgumentNullException.ThrowIfNull(plot);
        ArgumentNullException.ThrowIfNull(options);
        options = options.Validate(plot);
        RecordDeclaration(plot, options, declaration);
        if (ReferenceEquals(_plot, plot) && _options == options) { return; }

        bool newDomain = _plot.Kind != plot.Kind || _plot.Domain?.Kind != plot.Domain?.Kind
            || _plot.Domain?.Scale != plot.Domain?.Scale || _plot.ValueScale != plot.ValueScale;
        bool newRange = _options.DomainAxis.Range != options.DomainAxis.Range || _options.ValueAxis.Range != options.ValueAxis.Range;
        if (newDomain || newRange || !options.PanAndZoom) { _viewport = ChartViewport.Full; }
        if ((_plot.Domain is null) != (plot.Domain is null)) { _hidden.Clear(); }

        _plot = plot;
        _options = options;
        _presentation.PrepareReadout(null);
        _hidden.RemoveWhere(IsMissingLegendKey);
        _pan.Cancel();
        _pressed = null;
        UpdateLegendControls();
        _presentation.MarkDirty(dataChanged: true);
        Invalidate(Affects.Measure | Affects.Paint);
        if (!Focusable && IsFocused) { Surface?.RevalidateFocus(); }
        if (_selected is { } key && !IsEligible(key)) { SelectPoint(null); }
    }

    private bool IsMissingLegendKey(string key) =>
        _plot.Domain is null ? !_plot.TrySlice(key, out _) : !_plot.ContainsSeries(key);

    private void RecordDeclaration(ChartPlot plot, ChartOptions options, DeclaredChange declaration)
    {
        var (authoredPlot, authoredOptions) = _authored ?? (ChartPlot.Empty, ChartOptions.Default);
        switch (declaration)
        {
            case DeclaredChange.Plot:
                _authored = (plot, authoredOptions == options ? options : authoredOptions.Validate(plot));
                break;
            case DeclaredChange.Options:
                _authored = (authoredPlot, ReferenceEquals(authoredPlot, plot) ? options : options.Validate(authoredPlot));
                break;
            case DeclaredChange.Configuration:
                _authored = (plot, options);
                break;
            case DeclaredChange.Reset:
                _authored = null;
                break;
        }
    }

    private bool IsEligible(ChartPointKey key)
    {
        if (!_options.PointInteraction) { return false; }
        if (_plot.Domain is null)
        {
            return !_hidden.Contains(key.PointKey) && _plot.TrySlice(key.PointKey, out int i) && _plot.Slices[i].Value > 0;
        }
        return key.SeriesKey is { } series && !_hidden.Contains(series)
            && _plot.TrySample(key, out _, out var sample) && sample.Point.Value is { } value
            && (!_plot.IsBar || value != 0);
    }

    private void SelectPoint(ChartPointKey? key)
    {
        if (_selected == key) { return; }
        DamageMark(_selected);
        _selected = key;
        DamageMark(_selected);
        _selectionChanged.Raise(EventArgs.Empty);
    }

    private void SetViewport(ChartViewport viewport)
    {
        if (_viewport == viewport) { return; }
        _viewport = viewport;
        _presentation.MarkDirty();
        Invalidate(Affects.Paint);
    }

    private void EnsureGeometry()
    {
        if (!_presentation.Refresh()) { return; }
        _hover = HoverMark(_presentation);
        PrepareReadout();
    }

    private ChartMark? HoverMark(Presentation picture) =>
        _pointer is { } pointer && CanTakeInput && _options.PointInteraction ? picture.Geometry.Hit(pointer) : null;

    private void PrepareReadout() => _presentation.PrepareReadout(_hover);

    private protected enum DeclaredChange { None, Plot, Options, Configuration, Reset }
}

/// <summary>An immutable snapshot of the observation activated in a chart.</summary>
public sealed class ChartPointEventArgs : EventArgs
{
    internal ChartPointEventArgs(ChartPointKey key, double value, InvocationContext invocation)
    {
        Key = key;
        Value = value;
        Invocation = invocation;
    }

    /// <summary>Gets the stable series and point identity.</summary>
    public ChartPointKey Key { get; }

    /// <summary>Gets the observation's numerical value or the slice's original weight.</summary>
    public double Value { get; }

    /// <summary>Gets the actual routed input invocation.</summary>
    public InvocationContext Invocation { get; }
}
