// Design: ProgressBar.
// Look: A 4 high bar: Input track across the full width, Primary fill from the start edge to the fraction. No border,
//   no text inside; labels are separate controls. Disabled mixes both toward Background. SPECIFICATION.md wins on any
//   conflict; sizes are logical units, colours are theme roles.
// Feel: Indeterminate shows a Primary segment a quarter of the width that moves from start to end in 1.5 s and
//   repeats. It is the one continuous animation: it requests frames only while visible on a shown window and stops
//   when hidden, detached or set back to a fraction.

using System.Drawing;
using System.Globalization;

namespace SoloUI.Controls;

/// <summary>A compact determinate or indeterminate progress indicator using the UI clock.</summary>
public partial class ProgressBar : Control
{
    internal const float TrackHeight = 4;
    private readonly UITimer _animation;
    private readonly ValueChangeEvent<EventArgs> _valueChanged;
    private double _value;
    private bool _indeterminate;
    private long _started;
    private double _phase;

    /// <summary>Gets the immutable table for progress values and notification.</summary>
    public static new DesignTable<ProgressBar> DesignInfo { get; } =
        DesignTable.Extend<ProgressBar>(Control.DesignInfo, static () => new ProgressBar())
            .Value(nameof(Value), static bar => bar.Value, static (bar, value) => bar.Value = value,
                static (ProgressBar bar, out double value) => (value = bar.Value) != 0,
                static bar => bar.Value = 0, static (_, value) => value.ToString("R", CultureInfo.InvariantCulture) + "d")
            .Value(nameof(IsIndeterminate), static bar => bar.IsIndeterminate, static (bar, value) => bar.IsIndeterminate = value,
                static (ProgressBar bar, out bool value) => value = bar.IsIndeterminate,
                static bar => bar.IsIndeterminate = false, CodeWriters.Boolean)
            .Event<EventArgs>(nameof(ValueChanged), static (bar, handler) => bar.ValueChanged += handler,
                static (bar, handler) => bar.ValueChanged -= handler, isDefault: true)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Creates a zero-valued four-unit indicator with no ongoing animation.</summary>
    public ProgressBar()
    {
        _valueChanged = new(this, DeliverValueChanged);
        Composition.Add(new Visuals.PreparedFills(ResolveTrack, static () => new(0, TrackHeight), translates: true),
            CompositionLayer.Content);
        _animation = new(this) { Interval = TimeSpan.FromSeconds(1d / 60) };
        _animation.Tick += AnimationTick;
        HorizontalAlignment = Alignment.Stretch;
    }

    /// <summary>Occurs after Value changes.</summary>
    public event UIHandler<EventArgs> ValueChanged
    {
        add => _valueChanged.Add(value);
        remove => _valueChanged.Remove(value);
    }

    /// <summary>Gets or sets the finite completed fraction from zero through one.</summary>
    public double Value
    {
        get => _value;
        set
        {
            ThrowIfTerminal();
            if (!double.IsFinite(value) || value < 0 || value > 1) { throw new ArgumentOutOfRangeException(nameof(value)); }
            if (!Set(ref _value, value, Affects.Paint)) { return; }
            ValueRevision++;
            Window?.ActiveDesignSurface?.ProgressChanged?.Invoke(this, nameof(Value));
            _valueChanged.Raise(EventArgs.Empty);
        }
    }

    /// <summary>Gets or sets a travelling quarter-width segment instead of the completed fraction.</summary>
    public bool IsIndeterminate
    {
        get => _indeterminate;
        set
        {
            ThrowIfTerminal();
            if (!Set(ref _indeterminate, value, Affects.Paint)) { return; }
            ModeRevision++;
            SynchronizeAnimation();
            Window?.ActiveDesignSurface?.ProgressChanged?.Invoke(this, nameof(IsIndeterminate));
        }
    }

    internal int ValueRevision { get; private set; }
    internal int ModeRevision { get; private set; }

    /// <summary>Handles a value change before public handlers.</summary>
    protected virtual ValueTask OnValueChanged(EventArgs e) => default;

    /// <summary>Starts animation only after the control has a real arranged surface.</summary>
    protected override void ArrangeCore(SizeF size) => SynchronizeAnimation();

    /// <summary>Stops animation when the control leaves its window.</summary>
    protected override void OnDetached(Window window)
    {
        _animation.Stop();
        base.OnDetached(window);
    }

    private Visuals.RectangleFills ResolveTrack(in RectangleF bounds, in PaintContext context)
    {
        var track = new RectangleF(bounds.X, bounds.Y, bounds.Width, Math.Min(TrackHeight, bounds.Height));
        var theme = context.Theme;
        bool disabled = context.State == VisualState.Disabled;
        var background = new Visuals.RectangleFill(track, disabled ? theme.StateColor(theme.Input, VisualState.Disabled) : theme.Input);
        if (track.Width == 0 || track.Height == 0) { return new(background); }
        var fill = track;
        if (_indeterminate)
        {
            double left = (track.Width * 1.25 * _phase) - (track.Width * 0.25);
            double right = left + (track.Width * 0.25);
            fill.X += (float)Math.Max(0, left);
            fill.Width = (float)Math.Max(0, Math.Min(track.Width, right) - Math.Max(0, left));
        }
        else { fill.Width *= (float)_value; }
        return new(background, new(fill, disabled ? theme.StateColor(theme.Primary, VisualState.Disabled) : theme.Primary));
    }

    private void SynchronizeAnimation()
    {
        if (!_indeterminate || !CanAnimate()) { _animation.Stop(); return; }
        if (!_animation.IsRunning && Application.Current is { } application)
        {
            _started = application.Timestamp;
            _phase = 0;
            _animation.Start();
        }
    }

    private bool CanAnimate() => IsVisibleInTree && Surface?.Host?.Native is not null
        && Surface?.Host?.Configuration.State != WindowState.Minimized && !IsDisposingOrDisposed;

    private ValueTask AnimationTick(object sender, EventArgs e)
    {
        if (!CanAnimate() || !_indeterminate || Application.Current is not { } application)
        {
            _animation.Stop();
            return default;
        }
        _phase = ((application.Timestamp - _started) / (application.Time.TimestampFrequency * 1.5)) % 1;
        Invalidate(Affects.Paint);
        return default;
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing) { _animation.Stop(); }
        base.Dispose(disposing);
    }

    private ValueTask DeliverValueChanged(object sender, EventArgs args) => OnValueChanged(args);
}
