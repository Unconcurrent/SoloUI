using System.Drawing;

namespace SoloUI.Controls;

// Design: SplitView.
// Look: The panes divided by a 1 px Border line; the splitter hit area is the line plus one spacing unit. While
//   hovered or dragged the line draws 4 thick in Ring, centred on the line. SPECIFICATION.md wins on any conflict;
//   sizes are logical units, colours are theme roles.
// Feel: The resize cursor of its orientation over the hit area; dragging moves the split live, clamped by the panes'
//   minimum sizes.
/// <summary>Two panes divided by a splitter the user drags, or moves with the arrow keys once it has focus.</summary>
/// <remarks>
/// <para>
/// <see cref="Orientation"/> Horizontal places the panes side by side and Vertical one above the other.
/// <see cref="SplitterPosition"/> is the first pane's size along that axis, kept within both panes' MinimumSize, the first
/// pane's minimum winning when both cannot fit, and on whole physical pixels. A pane with no content, or hidden content,
/// gives the whole area to the other and hides the splitter.
/// </para>
/// <para>
/// The splitter takes focus when pressed but is not a Tab stop, so Tab does not stop at every splitter in a window.
/// <see cref="SplitterPositionChanged"/> reports every change, resizing included, with the value-entry semantics of section 8.
/// </para>
/// </remarks>
public partial class SplitView : Control
{
    private readonly SplitPane _firstPane;
    private readonly SplitPane _secondPane;
    private readonly SplitterBar _splitter;
    private readonly ValueChangeEvent<EventArgs> _positionChanged;
    private readonly Action _raisePositionChanged;
    private Orientation _orientation = Orientation.Horizontal;
    private FixedPane _fixedPane = FixedPane.First;
    private float? _declaredPosition;

    private SplitterIntent _splitterIntent = new(float.NaN, 0, false);
    private float _position;
    private float _lastRoom;
    private bool _laidOut;
    private bool _showFocusedPaneIndicator;

    /// <summary>Creates an empty split view with its panes side by side.</summary>
    public SplitView()
    {
        _positionChanged = new ValueChangeEvent<EventArgs>(this);
        _raisePositionChanged = () =>
        {
            if (CanDeliverOwnedEvent)
            {
                _positionChanged.Raise(EventArgs.Empty);
            }
        };
        _firstPane = new SplitPane(this);
        _secondPane = new SplitPane(this);
        _splitter = new SplitterBar(this);
        AddPart(_firstPane, above: false);
        AddPart(_secondPane, above: false);
        AddPart(_splitter, above: true);
    }

    /// <summary>Occurs when <see cref="SplitterPosition"/> changes, by dragging, keys, code or resizing.</summary>
    public event UIHandler<EventArgs>? SplitterPositionChanged
    {
        add => _positionChanged.Add(value);
        remove => _positionChanged.Remove(value);
    }

    /// <summary>Gets whether this is a plain SplitView, which paints nothing but its background.</summary>
    internal override bool IsPlainPainter => GetType() == typeof(SplitView);

    /// <summary>Gets or sets whether the divider marks the side whose content receives the keyboard. False by default.</summary>
    public bool ShowFocusedPaneIndicator
    {
        get => _showFocusedPaneIndicator;
        set => Set(ref _showFocusedPaneIndicator, value, Affects.Paint);
    }

    internal override bool PaintsDescendantKeyboardFocus => _showFocusedPaneIndicator;

    internal bool UseOpaqueSplitter { get; init; }

    internal int FocusedPaneSide()
    {
        if (!_showFocusedPaneIndicator || Surface?.FocusedControl is not { HasKeyboardFocus: true } focus) { return 0; }
        for (Control? control = focus; control is not null && control != this; control = control.Parent)
        {
            if (control == _firstPane) { return -1; }
            if (control == _secondPane) { return 1; }
        }
        return 0;
    }

    /// <summary>Gets or sets the first pane's control: left when side by side, top when stacked.</summary>
    /// <exception cref="InvalidOperationException">Set to a control that already has another parent.</exception>
    /// <exception cref="ObjectDisposedException">The split view or the control is disposed.</exception>
    public Control? First
    {
        get => _firstPane.Slot.Content;
        set
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            _firstPane.Slot.Set(value);
        }
    }

    /// <summary>Gets or sets the second pane's control: right when side by side, bottom when stacked.</summary>
    /// <exception cref="InvalidOperationException">Set to a control that already has another parent.</exception>
    /// <exception cref="ObjectDisposedException">The split view or the control is disposed.</exception>
    public Control? Second
    {
        get => _secondPane.Slot.Content;
        set
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            _secondPane.Slot.Set(value);
        }
    }


    /// <summary>Gets the design declarations for this control's content.</summary>
    public static new DesignTable<SplitView> DesignInfo { get; } = DesignTable.Extend<SplitView>(
            Control.DesignInfo, static () => new SplitView())
        .CodeOnly(nameof(PersonalizationKey), "Application code assigns a stable splitter identity within a window scope.")
        .CodeOnly(nameof(PersistPersonalization), "Application code chooses whether to retain the splitter position.")
        .Slot(nameof(First), static control => control.First, static (control, value) => control.First = value)
        .Slot(nameof(Second), static control => control.Second, static (control, value) => control.Second = value)
        .Value(nameof(Orientation), static view => view.Orientation, static (view, value) => view.Orientation = value,
            static (SplitView view, out Orientation value) => (value = view._orientation) != Orientation.Horizontal,
            static view => view.Orientation = Orientation.Horizontal, static (_, value) => $"global::SoloUI.Orientation.{value}")
        .Value(nameof(FixedPane), static view => view.FixedPane, static (view, value) => view.FixedPane = value,
            static (SplitView view, out FixedPane value) => (value = view._fixedPane) != FixedPane.First,
            static view => view.FixedPane = FixedPane.First, static (_, value) => $"global::SoloUI.FixedPane.{value}")
        .Value(nameof(ShowFocusedPaneIndicator), static view => view.ShowFocusedPaneIndicator,
            static (view, value) => view.ShowFocusedPaneIndicator = value,
            static (SplitView view, out bool value) => value = view.ShowFocusedPaneIndicator,
            static view => view.ShowFocusedPaneIndicator = false, CodeWriters.Boolean)
        .Value(nameof(SplitterPosition), static view => view.SplitterPosition, static (view, value) => view.SplitterPosition = value,
            static (SplitView view, out float value) => view.TryGetDeclaredPosition(out value),
            static view => view.ResetSplitterPosition(), CodeWriters.Number)
        .Event<EventArgs>(nameof(SplitterPositionChanged), static (view, handler) => view.SplitterPositionChanged += handler,
            static (view, handler) => view.SplitterPositionChanged -= handler, isDefault: true)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets how the panes are placed: Horizontal side by side, the default, or Vertical stacked.</summary>
    public Orientation Orientation
    {
        get => _orientation;
        set
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown orientation.");
            }

            if (!Set(ref _orientation, value, Affects.Measure | Affects.Paint)) { return; }
            DesignOrientationRevision++;
            NoteSplitterIntent(authoring: false);
        }
    }

    /// <summary>Gets or sets which pane keeps its size when the view is resized. First by default.</summary>
    public FixedPane FixedPane
    {
        get => _fixedPane;
        set
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown pane.");
            }

            if (Set(ref _fixedPane, value, Affects.None))
            {
                if (_splitterIntent.Settled) { _splitterIntent = new(_position, _lastRoom, true); }
                DesignFixedPaneRevision++;
                NotifyDesignSplitView();
            }
        }
    }

    /// <summary>Gets or sets the first pane's size along the split, in logical units, on whole physical pixels.</summary>
    /// <remarks>Before the first layout the value is kept as set and limited by the panes' minimum sizes when laid out.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">Set to a value that is not finite.</exception>
    /// <exception cref="ObjectDisposedException">The split view is disposed.</exception>
    public float SplitterPosition
    {
        get => _laidOut || float.IsNaN(_splitterIntent.Value) ? _position : _splitterIntent.Value;
        set => SetPositionDeclaration(value, authoring: false);
    }

    private bool TryGetDeclaredPosition(out float value)
    {
        value = _declaredPosition.GetValueOrDefault();
        return _declaredPosition.HasValue;
    }

    private void ResetSplitterPosition() => SetPositionDeclaration(null, authoring: false);

    private void SetPositionDeclaration(float? value, bool authoring)
    {
        VerifyMutable();
        if (value is float position && !float.IsFinite(position))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "The position must be finite.");
        }
        bool declarationChanged = _declaredPosition != value;
        _declaredPosition = value;
        RequestSplitterPosition(value ?? float.NaN, authoring, declarationChanged);
    }

    private bool IsHorizontal => _orientation == Orientation.Horizontal;

    private ThemeMetrics Metrics => EffectiveTheme.Metrics;

    private float SplitterThickness => (float)Math.Min(float.MaxValue, (double)Metrics.BorderWidth + Metrics.SpacingUnit);

    /// <summary>Moves the splitter by a user's drag or key, through the same limits as any other change.</summary>
    internal void MoveSplitterTo(float position)
    {
        if (_fixedPane == FixedPane.None && _splitterIntent.Settled && ClampToPanes(position, _lastRoom) == _position) { return; }
        RequestSplitterPosition(position, authoring: false, declarationChanged: false);
    }

    private void RequestSplitterPosition(float position, bool authoring, bool declarationChanged)
    {
        var current = _splitterIntent.Settled ? _position : _splitterIntent.Value;
        bool changed = declarationChanged || !current.Equals(position);
        if (changed) { _splitterIntent = new(position, 0, false); }
        Invalidate(Affects.Measure | Affects.Paint);
        if (changed) { NoteSplitterIntent(authoring); }
    }

    // One path for every change of the rendered position; a change made by layout is reported as its own turn.
    private void ApplyPosition(float position)
    {
        if (position == _position && _laidOut)
        {
            return;
        }

        var changed = _laidOut && position != _position;
        _position = position;
        if (changed)
        {
            Application.Current?.Posts.Post(new PostedWork(_raisePositionChanged));
        }
    }
}

/// <summary>One pane of a split view, holding its content.</summary>
internal sealed class SplitPane : Control
{
    // An internal part carrying First or Second, which the split view describes as its slots.


    private readonly SplitView _owner;

    // The content is the container's own, so its structural hooks run on the container, even while it is disposed.
    public SplitPane(SplitView owner)
    {
        _owner = owner;
        Slot = new ContentSlot<Control>(this);
    }

    internal override Control StructuralOwner => _owner;

    internal override bool IsPlainPainter => true;

    public ContentSlot<Control> Slot { get; }

    /// <summary>Gets whether the pane has content to show.</summary>
    public bool IsShown => Slot.Content is { Visible: true };

    internal override bool HasWidthDependentHeight => Slot.Content is { Visible: true, HasWidthDependentAutoHeight: true };

    internal override float HeightForArrangedWidth(float width, float measuredHeight) =>
        HeightForPaneWidth(width, measuredHeight, SettledAlignedHeight);

    internal float HeightForPaneWidth(float width, float measuredHeight, ReadAlignedHeight aligned) =>
        Slot.Content is { Visible: true } child ? aligned(child, 0, width, Alignment.Stretch) : measuredHeight;

    protected override SizeF MeasureCore(SizeF available) =>
        Padding.Outset(Slot.Content?.Measure(Padding.Inset(available)) ?? SizeF.Empty);

    internal RectangleF ContentPlacement(RectangleF slot)
    {
        var padding = Padding;
        var bounds = new RectangleF(new PointF(slot.X + padding.Left, slot.Y + padding.Top), padding.Inset(slot.Size));
        return bounds;
    }

    // The content fills its pane, as panels of a split container do, whatever its own alignment.
    protected override void ArrangeCore(SizeF size) =>
        Slot.Content?.ArrangeAligned(ContentPlacement(new RectangleF(PointF.Empty, size)), Alignment.Stretch, Alignment.Stretch);
}
