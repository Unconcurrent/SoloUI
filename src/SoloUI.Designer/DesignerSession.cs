using System.Runtime.CompilerServices;
using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

/// <summary>Edits recorded startup declarations on an original, shown window.</summary>
public sealed partial class DesignerSession : IDisposable
{
    private static readonly ConditionalWeakTable<Window, DesignDocument> _documents = new();
    private readonly Window _original;
    private readonly WindowHost _showing;
    private readonly Control? _previousFocus;
    private readonly DesignCatalog _catalog;
    private readonly Window _companion;
    private readonly Window _toolboxWindow;
    private readonly DesignDocument _document;
    private readonly DesignFile _file;
    private readonly PartialWriter _writer;
    private readonly string _windowClass;
    private readonly SelectionOverlay _overlay = new();
    private readonly UITimer _save;
    private readonly ScrollView _propertyView;
    private readonly StackPanel _properties = new() { Spacing = 8 };
    private readonly Label _selectionLabel = new();
    private readonly Label _status = new();
    private DesignSurface? _surface;
    private bool _disposed;
    private readonly Func<Window, bool, Result<Exception>>? _mountCompanion;
    private Func<object, DesignMember, bool>? _hostedMemberFilter;

    private DesignerSession(Window original, DesignCatalog catalog, string windowNamespace, string windowClass,
        Func<Window, bool, Result<Exception>>? mountCompanion = null, Action<WrittenSource>? writeSource = null)
    {
        _mountCompanion = mountCompanion;
        _original = original;
        _showing = original.Host ?? throw new InvalidOperationException("The designer needs a shown window.");
        _previousFocus = original.FocusedControl;
        _history = _histories.GetValue(_showing, static _ => new History());
        _catalog = catalog;
        _windowClass = windowClass;
        var definition = original.DesignDefinition ?? throw new InvalidOperationException("The window has no recorded design.");
        _document = _documents.GetValue(original, _ => new DesignDocument(definition));
        _writer = new(catalog, windowNamespace, windowClass);
        _file = new(_document, _writer, writeSource);
        _propertyView = new ScrollView { Dock = Edges.Fill, Content = _properties };
        _companion = new Window
        {
            Title = "Window designer",
            Size = new SizeF(340, 520),
            Padding = new Thickness(12),
            Controls = [_propertyView, _status],
        };
        var footer = BuildHistoryBar();
        footer.Dock = Edges.Bottom;
        PrepareInspectorActions(footer);
        _companion.Controls.Insert(0, footer);
        _companion.Controls.Insert(1, _structureCommands!);
        _companion.Controls.Insert(2, BuildInspectorHeader());
        _companion.Controls.Insert(3, BuildTree());
        _tree.Visible = false;
        _status.Dock = Edges.Bottom;
        _save = new UITimer(_companion) { Interval = TimeSpan.FromMilliseconds(180) };
        _save.Tick += (_, _) =>
        {
            _save.Stop();
            if (IsActive) { Flush(); }
            return default;
        };
        _toolboxWindow = BuildToolboxWindow();
        RegisterCompanionLifetime(_companion);
        RegisterCompanionLifetime(_toolboxWindow);
    }

    /// <summary>Opens the inspector and component toolbox for the original window's recorded design.</summary>
    /// <param name="original">The shown application window.</param>
    /// <param name="catalog">The built-in and explicitly registered application types.</param>
    /// <param name="windowNamespace">The generated partial's namespace from the project template.</param>
    /// <param name="windowClass">The generated partial's window class from the project template.</param>
    /// <returns>The live session, or the original refusal from opening it.</returns>
    public static Result<DesignerSession, Exception> Open(
        Window original, DesignCatalog catalog, string windowNamespace, string windowClass)
        => OpenHosted(original, catalog, windowNamespace, windowClass, null);

    internal static Result<DesignerSession, Exception> OpenHosted(
        Window original, DesignCatalog catalog, string windowNamespace, string windowClass,
        Func<Window, bool, Result<Exception>>? mountCompanion, Action<WrittenSource>? writeSource = null)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(catalog);
        var session = new DesignerSession(original, catalog, windowNamespace, windowClass, mountCompanion, writeSource);
        try
        {
            var shown = session.ShowCompanions();
            if (!shown.IsSuccess)
            {
                session.Dispose();
                return new(shown.Error);
            }

            session._surface = original.AttachDesigner(session.OnOriginalInput, session._overlay, session.OriginalRetired);
            session._surface.TouchInput = session.OnOriginalTouch;
            session._surface.AllowsTouchControls = session.AllowsDesignCalendarTouch;
            original.Closing += session.GuardOriginalClose;
            session._surface.LayoutSettled = session.OnInspectorLayoutSettled;
            session._surface.AllowsViewportWheel = session.AllowsViewportWheel;
            session.SetLayoutProjectionCallbacks();
            session.ConnectPopupToolbox(session._surface);
            session._surface.RevealKeyboardChanged = session.RevealKeyboardChanged;
            session._surface.OverlayCovers = session._overlay.Covers;
            session._surface.CursorChanged = session.OnInspectorCursorChanged;
            session._surface.PopupPolicyChanged = session.QueuePopupPolicyRefresh;
            session._surface.ToolTipTextChanged = session.OnInspectorToolTipTextChanged;
            session._surface.ChoiceErrorTextChanged = session.OnInspectorChoiceErrorTextChanged;
            session._surface.DropCapabilityChanged = session.OnInspectorDropCapabilityChanged;
            session._surface.InputEligibilityChanged = session.OnInspectorInputEligibilityChanged;
            session._surface.ComboItemsChanged = session.OnInspectorComboItemsChanged;
            session._surface.ComboChoiceChanged = session.OnInspectorComboChoiceChanged;
            session._surface.HostedTextChanged = session.OnInspectorHostedTextChanged;
            session._surface.LinkCaptionChanged = session.OnLinkCaptionChanged;
            session._surface.TreeNodeStateChanged = session.OnInspectorTreeNodeStateChanged;
            session._surface.PasswordDeclarationChanged = session.OnInspectorPasswordDeclarationChanged;
            session._surface.TextFieldChanged = session.OnInspectorTextFieldChanged;
            session._surface.ColumnSortabilityDeclarationChanged = session.OnInspectorColumnSortabilityDeclarationChanged;
            session._surface.ContextMenuChanged = session.OnInspectorContextMenuChanged;
            session._surface.StackCrossAlignmentChanged = session.OnInspectorStackCrossAlignmentChanged;
            session._surface.ScrollViewRequestChanged = session.OnInspectorScrollViewRequestChanged;
            session._surface.RadioCheckedChanged = session.OnInspectorRadioCheckedChanged;
            session._surface.MenuItemCheckChanged = session.OnInspectorMenuItemCheckChanged;
            session._surface.SelectionModeChanged = session.OnInspectorSelectionModeChanged;
            session._surface.SelectionBoundaryChanged = session.OnInspectorSelectionBoundaryChanged;
            session._surface.CheckBoxStateChanged = session.OnInspectorCheckBoxStateChanged;
            session._surface.ToggleStateChanged = session.OnInspectorToggleStateChanged;
            session._surface.TextAreaChanged = session.OnInspectorTextAreaChanged;
            session._surface.VirtualSettingsChanged = session.OnInspectorVirtualSettingsChanged;
            session._surface.ImagePresentationChanged = session.OnInspectorImagePresentationChanged;
            session._surface.ScrollDecisionChanged = session.QueueScrollDecision;
            session._surface.WindowStateChanged = session.RefreshWindowState;
            session._surface.GridSeparatorsChanged = session.OnInspectorGridSeparatorsChanged;
            session._surface.DatePickerChanged = session.OnInspectorDatePickerChanged;
            session._surface.NumericRangeChanged = session.OnInspectorNumericRangeChanged;
            session._surface.SliderRangeChanged = session.OnInspectorSliderRangeChanged;
            session._surface.LabelTextLayoutChanged = session.OnInspectorLabelTextLayoutChanged;
            session._surface.PanelThemeBackgroundChanged = session.OnInspectorPanelThemeBackgroundChanged;
            session._surface.ProgressChanged = session.OnInspectorProgressChanged;
            session._surface.StandaloneScrollBarChanged = session.OnInspectorStandaloneScrollBarChanged;
            session._surface.SplitViewChanged = session.OnInspectorSplitViewChanged;
            session._surface.TabSelectionChanged = session.OnInspectorTabSelectionChanged;
            session._surface.LayoutCursor = session.LayoutCursorAt;
            session._surface.LayoutToolTip = session.ReadResizeHelp;
            session._surface.TabCloseFlagChanged = session.OnInspectorTabCloseFlagChanged;
            session._surface.AttachToolboxCompanion(session._toolboxWindow);
            session.RefreshTree();
            session.Select(session._history.Selection is { } selected && session.IsLiveAuthoringOwner(selected)
                ? selected : original);
            if (session._document.PendingOutput) { session.ScheduleOutput(); }
            session.PositionCompanions();
            return new(session);
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    internal Window Companion => _companion;
    internal Window ToolboxWindow => _toolboxWindow;
    internal Control? Selection => _overlay.Selection;

    /// <summary>Gets whether the original showing still has this design session.</summary>
    public bool IsActive => !_disposed;

    /// <summary>Finishes pending output and restores application input.</summary>
    public void Dispose()
    {
        try { Detach(); }
        finally { DisposeCompanions(); }
    }

    private void Detach()
    {
        if (_disposed) { return; }
        _disposed = true;
        foreach (var observer in _hostedChecks) { observer.Detach(); }
        _hostedChecks.Clear();
        _original.Closing -= GuardOriginalClose;
        CloseDesignMenus(0);
        CloseDesignCalendar();
        RetirePendingDrafts();
        RetireInspectorExitDrafts();
        _placementInspector = null;
        _buttonStyleRow = null;
        _orientationRow = null;
        _imageSizingRow = null;
        _windowStateRow = null;
        _imageSourceRow = null;
        _visibleRow = null;
        _allowDropRow = null;
        _inputEligibilityRows.Clear();
        _tabIndexRow = null;
        _themeRow = null;
        _spacingRow = null;
        _iconRows.Clear();
        _cursorRow = null;
        _toolTipTextRow = null;
        _choiceErrorTextRow = null;
        _comboItemsRow = null;
        _comboIndexRow = null;
        _comboEditableRow = null;
        _hostedTextRow = null;
        _linkCaptionRow = null;
        _hasChildrenRow = null;
        _passwordReadout = null;
        _textFieldRows.Clear();
        _columnRows.Clear();
        _contextMenuRow = null;
        _crossAlignmentRow = null;
        _crossAlignmentReadout = null;
        _scrollModeRows.Clear();
        _scrollOffsetRow = null;
        _scrollViewReadout = null;
        _radioCheckedRow = null;
        _menuCheckRow = null;
        _selectionModeRow = null;
        _selectionBoundaryRow = null;
        _checkedStateRow = null;
        _toggleStateRow = null;
        _textAreaValueRows.Clear();
        _textAreaLinesGeometry = null;
        _virtualSettingRows.Clear();
        _popupPolicyRows.Clear();
        _popupPolicyShowing = null;
        _virtualReadout = null;
        _panelThemeBackgroundRow = null;
        _progressModeRow = null;
        _progressValueRow = null;
        _scrollBarRows.Clear();
        _splitViewRows.Clear();
        _tabIndexObserver = null;
        _tabCloseFlagObserver = null;
        _threeStateRow = null;
        _thicknessRows.Clear();
        _alignmentRows.Clear();
        _geometryRows.Clear();
        _geometryReadout = null;
        _gridRows.Clear();
        _gridSeparatorsRow = null;
        _gridCellRows.Clear();
        _chartConfigurationRow = null;
        _dateValueRow = null;
        _numericFormatWatch?.Stop();
        _numericRangeRows.Clear();
        _sliderRangeRows.Clear();
        _labelTextRows.Clear();
        _gridCellReadout = null;
        _colorRows.Clear();
        _save.Stop();
        _layout = null;
        StopHeldViewportBar();
        StopSplitDivider();
        ClearRevealNavigation();
        _overlay.Preview = null;
        _overlay.Hover = null;
        ClearSemanticToolboxCue();
        _placing = null;
        _placementCard = null;
        ClearArmedToolboxVisual();
        _toolboxPress = null;
        UpdateToolboxCursors(null);
        _clipboard = null;
        _textEdit = null;
        var surface = _surface;
        _surface = null;
        if (surface is not null && _document.PendingOutput) { Flush(); }
        surface?.Dispose();
        if (surface is not null && _original.Host == _showing && !_showing.IsRetiring &&
            _previousFocus is { IsDisposingOrDisposed: false } focus
            && ReferenceEquals(focus.Window, _original))
        {
            _ = focus.Focus();
        }
    }

    private void OriginalRetired()
    {
        if (!_disposed) { Dispose(); }
    }

    private ValueTask OnOriginalInput(object sender, RoutedInputEventArgs args)
    {
        if (args is KeyEventArgs key &&
            (CancelHeldMove(key, intercepted: true) || CancelHeldViewportBar(key, intercepted: true) ||
            CancelHeldSplitDivider(key, intercepted: true))) { return default; }
        if (args is KeyEventArgs { Key: Key.F12, Modifiers: KeyModifiers.None, IsDown: true, IsRepeat: false })
        {
            return CloseDesignerAsync();
        }
        if (args is KeyEventArgs { Key: Key.Escape, Modifiers: KeyModifiers.None, IsDown: true, IsRepeat: false })
        {
            if (CancelToolboxPlacement()) { return default; }
        }
        if (args is KeyEventArgs { Key: Key.Enter, Modifiers: KeyModifiers.None, IsDown: true, IsRepeat: false })
        {
            PlaceFromKeyboard();
        }
        if (IsActive && args is PointerEventArgs pointer && _surface is { } surface)
        {
            return RouteOriginalPointer(pointer, surface);
        }
        return IsActive && args is KeyEventArgs navigation ? RouteDocumentKey(navigation) : default;
    }

    private bool AllowsViewportWheel() =>
        IsActive && _placing is null && _toolboxPress is null;

    private async ValueTask CloseDesignerAsync()
    {
        if (IsActive && _original.Host == _showing && !_showing.IsRetiring)
        {
            _ = await _companion.CloseAsync();
        }
    }

    private void Select(object selected)
    {
        if (_group.Length > 0 && (_group[^1] != selected || !_group.All(SelectableMember))) { _group = []; }
        _overlay.Group = _group;
        ClearRevealNavigation();
        _menuSelectionRevision++;
        RetirePendingDrafts();
        RetireInspectorExitDrafts();
        _windowStateRow = null;
        _placementInspector = null;
        _buttonStyleRow = null;
        _orientationRow = null;
        _imageSizingRow = null;
        _imageSourceRow = null;
        _visibleRow = null;
        _allowDropRow = null;
        _inputEligibilityRows.Clear();
        _tabIndexRow = null;
        _themeRow = null;
        _spacingRow = null;
        _iconRows.Clear();
        _cursorRow = null;
        _toolTipTextRow = null;
        _choiceErrorTextRow = null;
        _comboItemsRow = null;
        _comboIndexRow = null;
        _comboEditableRow = null;
        _hostedTextRow = null;
        _linkCaptionRow = null;
        _hasChildrenRow = null;
        _passwordReadout = null;
        _textFieldRows.Clear();
        _columnRows.Clear();
        _contextMenuRow = null;
        _crossAlignmentRow = null;
        _crossAlignmentReadout = null;
        _scrollModeRows.Clear();
        _scrollOffsetRow = null;
        _scrollViewReadout = null;
        _radioCheckedRow = null;
        _menuCheckRow = null;
        _selectionModeRow = null;
        _selectionBoundaryRow = null;
        _checkedStateRow = null;
        _toggleStateRow = null;
        _textAreaValueRows.Clear();
        _textAreaLinesGeometry = null;
        _virtualSettingRows.Clear();
        _popupPolicyRows.Clear();
        _popupPolicyShowing = null;
        _virtualReadout = null;
        _panelThemeBackgroundRow = null;
        _progressModeRow = null;
        _progressValueRow = null;
        _scrollBarRows.Clear();
        _splitViewRows.Clear();
        _tabIndexObserver = null;
        _tabCloseFlagObserver = null;
        _threeStateRow = null;
        _thicknessRows.Clear();
        _alignmentRows.Clear();
        _geometryRows.Clear();
        _geometryReadout = null;
        _gridRows.Clear();
        _gridSeparatorsRow = null;
        _gridCellRows.Clear();
        _chartConfigurationRow = null;
        _dateValueRow = null;
        _numericFormatWatch?.Stop();
        _numericRangeRows.Clear();
        _sliderRangeRows.Clear();
        _labelTextRows.Clear();
        _gridCellReadout = null;
        _colorRows.Clear();
        _textEdit = null;
        CloseInspectorActions();
        if (!ReferenceEquals(selected, _selected)) { _propertyView.ScrollOffset = PointF.Empty; }
        _selected = selected;
        SyncInspectorSelection();
        _menuSelection = CaptureMenuSelection(selected);
        _submenuSelection = CaptureSubmenuSelection(selected);
        _toolTipSelection = ReadToolTipSelection(selected);
        UpdateOwnedChildSelection(selected);
        SelectOwnedContent(selected);
        _history.Selection = IsLiveAuthoringOwner(selected) ? selected : null;
        _overlay.Selection = _quietHostedSelection ? null : selected as Control;
        RefreshResizeGrips();
        _showing.Application.Boundary.Observe(SelectTreeNodeAsync(selected));
        _surface?.InvalidateOverlay();
        while (_properties.Controls.Count > 0)
        {
            var child = _properties.Controls[^1];
            _properties.Controls.RemoveAt(_properties.Controls.Count - 1);
            child.Dispose();
        }

        _propertySections.Clear();
        var item = _document.Find(selected);
        if (item is null)
        {
            _properties.Controls.Add(new Label { Text = "This control was created at runtime." });
            RefreshInspectorSections();
            return;
        }

        if (_group.Length == 0) { AddPropertyGroups(item); }
        else { AddSharedProperties(item); }
        RefreshInspectorSections();
    }

    private object? ReadInitialPropertyValue(object instance, DesignMember member, IDesignValue value, bool readLive)
    {
        if (readLive || IsFirstTextFamilyMember(member) || ReadsLiveComboValue(member) ||
            _document.Declaration(instance, member) is not { } recorded)
        {
            return value.Read(instance);
        }
        return recorded.Value;
    }

    private object? ReadInitialPropertyValue(DesignObject item, DesignMember member, IDesignValue value,
        HostedTextLifetime? hosted, MenuValueDraft? menuValue, RadioDraft? radioDraft, ScrollViewDraft? scrollViewDraft,
        CrossAlignmentDraft? crossAlignmentDraft) =>
        crossAlignmentDraft is not null ? crossAlignmentDraft.Stack.CrossAlignment :
            scrollViewDraft?.InitialValue ?? ReadInitialPropertyValue(item.Instance, member, value,
                hosted.HasValue || menuValue is not null || radioDraft is not null);

    private bool EditValue(object instance, DesignMember member, IDesignValue value, PropertyEditor editor, StackPanel section,
        Action change, Control? liveEditor = null) =>
        EditValue(instance, member, value, editor.Control, section, message => editor.ErrorText = message, change, liveEditor);

    private bool EditValue(object instance, DesignMember member, IDesignValue value, Control editor, StackPanel section,
        Action<string> showError, Action change, Control? liveEditor = null, HostedTextLifetime? hosted = null, int? ownerAttachment = null)
    {
        if (!CanEdit(instance, editor, section, showError, member)) { return false; }
        if (!CheckHostedTextLifetime(instance, member, hosted, showError)) { return false; }
        try
        {
            var before = Snapshot(instance, member, value);
            var hostedSizeBefore = ReadHostedSizePresentation(instance, member);
            VerifyAuthoringOwner(instance, member);
            change();
            if (!CanEdit(instance, editor, section, showError, member)) { return false; }
            if (ownerAttachment is int expected && instance is Control controlOwner && controlOwner.Attachment != expected)
            {
                showError(_retiredObjectMessage);
                return false;
            }
            if (!CheckHostedTextLifetime(instance, member, hosted, showError)) { return false; }
            RecordValueEdit(before, liveEditor, hosted: hosted, hostedSizeBefore: hostedSizeBefore);
            RefreshSelectionName(instance);
            showError(string.Empty);
            RefreshResizeGrips();
            _surface?.InvalidateOverlay();
            return true;
        }
        catch (Exception failure) when (failure is ArgumentException or InvalidOperationException)
        {
            if (IsInspectorControlCurrent(instance, editor, section)) { showError(failure.Message); }
            return false;
        }
    }

    private bool IsInspectorControlCurrent(object instance, Control control, StackPanel section) =>
        IsActive && ReferenceEquals(_selected, instance) && ReferenceEquals(control.Parent, section) &&
        ReferenceEquals(section.Parent, _properties);

    private bool CanEdit(object instance, PropertyEditor editor, StackPanel section) =>
        CanEdit(instance, editor.Control, section, message => editor.ErrorText = message);

    private bool CanEdit(object instance, Control editor, StackPanel section, Action<string> showError, DesignMember? member = null)
    {
        if (!IsInspectorControlCurrent(instance, editor, section)) { return false; }
        if (IsLiveMemberOwner(instance, member)) { return true; }
        showError(_retiredObjectMessage);
        return false;
    }

    private void ScheduleOutput()
    {
        if (!IsActive) { return; }
        _document.PendingOutput = true;
        if (_file.HasLiveSink) { Flush(); return; }
        _save.Stop();
        _save.Start();
    }

    private void Flush()
    {
        try
        {
            _ = _file.WriteChanged();
            _document.PendingOutput = false;
            _status.Text = string.Empty;
        }
        catch (IOException failure)
        {
            _status.Text = failure.Message;
        }
        catch (UnauthorizedAccessException failure)
        {
            _status.Text = failure.Message;
        }
        catch (InvalidOperationException failure)
        {
            _status.Text = failure.Message;
        }
    }
}
