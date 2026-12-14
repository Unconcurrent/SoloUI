using System.Drawing;
using SoloUI.Input;

namespace SoloUI;

/// <summary>Gives a designer session the existing window's hit testing, input and overlay layer.</summary>
public sealed partial class DesignSurface : IDisposable
{
    private readonly Window _window;
    private readonly UIHandler<RoutedInputEventArgs> _input;
    private readonly Action? _retired;
    private VisualPart? _overlay;
    private bool _disposed;

    internal DesignSurface(Window window, UIHandler<RoutedInputEventArgs> input, Action? retired)
    {
        _window = window;
        _input = input;
        _retired = retired;
    }

    /// <summary>Gets the original application window being edited.</summary>
    public Window Window => _window;

    internal Action? LayoutSettled { get; set; }
    internal Action<SurfaceRoot, DesignPointerGesture, TouchGesture>? TouchInput { get; set; }
    internal Func<Popup, bool>? AllowsTouchControls { get; set; }
    internal Func<Control, bool>? AcceptsControlInput { get; set; }
    internal Func<bool>? AllowsViewportWheel { get; set; }
    internal Action<Control>? CursorChanged { get; set; }
    internal Func<PointF, bool, Cursor?>? LayoutCursor { get; set; }
    internal Func<PointF, string?>? LayoutToolTip { get; set; }
    internal Action? PopupPolicyChanged { get; set; }
    internal Action<Control>? ToolTipTextChanged { get; set; }
    internal Action<Controls.ChoiceControl>? ChoiceErrorTextChanged { get; set; }
    internal Action<Control>? DropCapabilityChanged { get; set; }
    internal Action<Control>? InputEligibilityChanged { get; set; }
    internal Action<Controls.ComboBox>? ComboItemsChanged { get; set; }
    internal Action<Controls.ComboBox>? ComboChoiceChanged { get; set; }
    internal Action<object>? HostedTextChanged { get; set; }
    internal Action<Controls.LinkLabel>? LinkCaptionChanged { get; set; }
    internal Action<Controls.TreeView>? TreeNodeStateChanged { get; set; }
    internal Action<Controls.TextBox>? PasswordDeclarationChanged { get; set; }
    internal Action<Controls.TextField, string>? TextFieldChanged { get; set; }
    internal Action<Controls.TableColumn>? ColumnSortabilityDeclarationChanged { get; set; }
    internal Action<Control>? ContextMenuChanged { get; set; }
    internal Action<Controls.StackPanel>? StackCrossAlignmentChanged { get; set; }
    internal Action<Controls.ScrollView>? ScrollViewRequestChanged { get; set; }
    internal Action<Controls.RadioButton>? RadioCheckedChanged { get; set; }
    internal Action<Controls.MenuItem>? MenuItemCheckChanged { get; set; }
    internal Action<Controls.ItemView>? SelectionModeChanged { get; set; }
    internal Action<Control>? SelectionBoundaryChanged { get; set; }
    internal Action<Controls.CheckBox>? CheckBoxStateChanged { get; set; }
    internal Action<Control>? ToggleStateChanged { get; set; }
    internal Action<Controls.TextArea, string>? TextAreaChanged { get; set; }
    internal Action<Controls.VirtualItemsView>? VirtualSettingsChanged { get; set; }
    internal Action<Controls.Image>? ImagePresentationChanged { get; set; }
    internal Action? ScrollDecisionChanged { get; set; }
    internal Action? WindowStateChanged { get; set; }
    internal Action<Controls.Grid>? GridSeparatorsChanged { get; set; }
    internal Action<Controls.DatePicker>? DatePickerChanged { get; set; }
    internal Action<Controls.NumericBox>? NumericRangeChanged { get; set; }
    internal Action<Controls.Slider>? SliderRangeChanged { get; set; }
    internal Action<Controls.Label, string>? LabelTextLayoutChanged { get; set; }
    internal Action<Controls.Panel>? PanelThemeBackgroundChanged { get; set; }
    internal Action<Controls.ProgressBar, string>? ProgressChanged { get; set; }
    internal Action<Controls.SplitView>? SplitViewChanged { get; set; }
    internal Action<Controls.TabView>? TabSelectionChanged { get; set; }
    internal Action<Controls.TabPage>? TabCloseFlagChanged { get; set; }
    internal Action<Controls.ScrollBar>? StandaloneScrollBarChanged { get; set; }

    /// <summary>Finds the control at a point in this window's logical coordinates.</summary>
    /// <param name="point">The point to hit test.</param>
    /// <returns>The current hit control, if one exists.</returns>
    public Control? HitTest(PointF point)
    {
        VerifyLive();
        return _window.OwnSurface.Router.HitTest(point);
    }

    /// <summary>Tracks an eligible press from the current original-window design route.</summary>
    /// <param name="args">The pointer event currently delivered to the designer.</param>
    /// <returns>An identity scoped to this showing and attachment, or null for other events.</returns>
    public DesignPointerGesture? TrackPointerGesture(PointerEventArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        VerifyLive();
        return _window.Host is { IsRetiring: false } host && host.Root.Router.IsCurrentDesignPress(this, args)
            ? new DesignPointerGesture(this, host, args.Gesture) : null;
    }

    /// <summary>Schedules the existing window to repaint its design overlay.</summary>
    public void InvalidateOverlay()
    {
        VerifyLive();
        _window.Invalidate(Affects.Paint);
    }

    /// <summary>Ends design input interception and detaches its overlay.</summary>
    public void Dispose()
    {
        _window.VerifyOwnerThread();
        if (!_disposed)
        {
            ResetView();
            _disposed = true;
            MovePaint = null;
            ToolboxReflowPaint = null;
            ToolboxTreePaint = null;
            ToolboxColumns = null;
            PrepareMovePaint = null;
            LayoutProjectionChanged = null;
            RevealKeyboardChanged = null;
            OverlayCovers = null;
            LayoutSettled = null;
            AcceptsControlInput = null;
            TouchInput = null;
            AllowsTouchControls = null;
            AllowsViewportWheel = null;
            PopupInput = null;
            CursorChanged = null;
            LayoutCursor = null;
            LayoutToolTip = null;
            PopupPolicyChanged = null;
            ToolTipTextChanged = null;
            ChoiceErrorTextChanged = null;
            DropCapabilityChanged = null;
            InputEligibilityChanged = null;
            ComboItemsChanged = null;
            ComboChoiceChanged = null;
            HostedTextChanged = null;
            LinkCaptionChanged = null;
            TreeNodeStateChanged = null;
            PasswordDeclarationChanged = null;
            TextFieldChanged = null;
            ColumnSortabilityDeclarationChanged = null;
            ContextMenuChanged = null;
            StackCrossAlignmentChanged = null;
            ScrollViewRequestChanged = null;
            RadioCheckedChanged = null;
            MenuItemCheckChanged = null;
            SelectionModeChanged = null;
            SelectionBoundaryChanged = null;
            CheckBoxStateChanged = null;
            ToggleStateChanged = null;
            TextAreaChanged = null;
            VirtualSettingsChanged = null;
            ImagePresentationChanged = null;
            ScrollDecisionChanged = null;
            WindowStateChanged = null;
            GridSeparatorsChanged = null;
            DatePickerChanged = null;
            NumericRangeChanged = null;
            SliderRangeChanged = null;
            LabelTextLayoutChanged = null;
            PanelThemeBackgroundChanged = null;
            ProgressChanged = null;
            SplitViewChanged = null;
            TabSelectionChanged = null;
            TabCloseFlagChanged = null;
            StandaloneScrollBarChanged = null;
            ToolboxPointerLeft = null;
            _toolboxDrag?.Retire();
            OwnsToolboxPopup = null;
            ToolboxFocusLeft = null;
            ToolboxPopupPointerLeft = null;
            if (_toolboxCompanion is { } companion) { companion.ToolboxDesign = null; }
            PresentToolboxPopup(null);
            PopupLayoutSettled = null;
            _window.Host?.Application.Wake();
            var failures = default(CleanupFailures);
            failures.Capture(this, static session => session._window.EndDesignSurface(session, session._overlay));
            if (_retired is { } retired) { failures.Capture(retired, static callback => callback()); }
            failures.ThrowIfAny();
        }
    }

    internal void RecordOverlay(ControlPart part) => _overlay = (VisualPart)part;

    internal Func<Popup, RoutedInputEventArgs, ValueTask>? PopupInput { get; set; }

    internal ValueTask Deliver(RoutedInputEventArgs args, SurfaceRoot source)
    {
        args.Handled = true;
        return source.Root is Popup popup && PopupInput is { } route ? route(popup, args) : _input(_window, args);
    }

    private void VerifyLive()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _window.VerifyPartOwnerAccess();
    }
}

/// <summary>Identifies one routed pointer gesture without supplying capture or native input authority.</summary>
public sealed class DesignPointerGesture
{
    private readonly DesignSurface _attachment;
    private readonly WindowHost _showing;
    private readonly int _gesture;
    private readonly Func<bool>? _touchActive;

    internal DesignPointerGesture(DesignSurface attachment, WindowHost showing, int gesture)
    {
        _attachment = attachment;
        _showing = showing;
        _gesture = gesture;
    }

    internal DesignPointerGesture(DesignSurface attachment, WindowHost showing, Func<bool> touchActive)
        : this(attachment, showing, 0) => _touchActive = touchActive;

    /// <summary>Gets whether the original showing, design attachment and gesture are still live.</summary>
    public bool IsActive => _attachment.Window.ActiveDesignSurface == _attachment &&
        _showing.Root.Host == _showing && !_showing.IsRetiring &&
        (_touchActive?.Invoke() ?? _showing.Root.Router.OwnsPointerGesture(_gesture));

    /// <summary>Tests whether a current event belongs to the original gesture.</summary>
    /// <param name="args">The currently routed move or release.</param>
    /// <returns>True while this exact gesture owns that event.</returns>
    public bool Matches(PointerEventArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return _touchActive is null && IsActive && _gesture == args.Gesture && _showing.Root.Router.HasPointerGesture(args);
    }
}
