using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _dockMember =
        Control.DesignInfo.Members.Single(static member => member.Name == nameof(Control.Dock));
    private static readonly DesignMember _anchorMember =
        Control.DesignInfo.Members.Single(static member => member.Name == nameof(Control.Anchor));
    private PlacementInspector? _placementInspector;
    private bool _layoutEditorRefreshQueued;

    private static StackPanel CreatePropertyActions() =>
        new() { Orientation = Orientation.Horizontal, HorizontalAlignment = Alignment.Start };

    private void OnInspectorLayoutSettled()
    {
        RetireIneligibleLayout();
        RefreshResizeGrips();
        RetireStaleDesignCalendar();
        RefreshSemanticToolboxCue();
        RefreshPopupSubmenuCue();
        if (NeedsMenuContextRefresh()) { QueueMenuContextRefresh(); }
        if (_layoutEditorRefreshQueued || !NeedsInspectorLayoutRefresh()) { return; }
        _layoutEditorRefreshQueued = true;
        _showing.Application.Dispatcher.Post(() =>
        {
            _layoutEditorRefreshQueued = false;
            _placementInspector?.Refresh();
            _buttonStyleRow?.Refresh();
            _cursorRow?.Refresh();
            _orientationRow?.Refresh();
            _imageSizingRow?.Refresh();
            _selectionBoundaryRow?.Refresh();
            _visibleRow?.Refresh();
            _allowDropRow?.Refresh();
            foreach (var row in _inputEligibilityRows) { row.Refresh(); }
            _tabIndexRow?.Refresh();
            _themeRow?.Refresh();
            _spacingRow?.Refresh();
            foreach (var row in _iconRows) { row.Refresh(); }
            foreach (var row in _thicknessRows) { row.Refresh(); }
            foreach (var row in _colorRows) { row.Refresh(); }
            RefreshInspectorGeometry();
            _chartConfigurationRow?.Refresh();
        });
    }

    private void RefreshInspectorGeometry()
    {
        foreach (var row in _alignmentRows) { row.RefreshSettled(); }
        _geometryReadout?.Refresh();
        foreach (var row in _geometryRows) { row.Refresh(); }
        foreach (var row in _gridRows) { row.Refresh(); }
        _gridSeparatorsRow?.Refresh();
        _gridCellReadout?.Refresh();
        foreach (var row in _gridCellRows) { row.Refresh(); }
        _scrollViewReadout?.Refresh();
        _textAreaLinesGeometry?.Refresh();
        _virtualReadout?.Refresh();
        _crossAlignmentReadout?.Refresh();
        _passwordReadout?.Refresh();
        foreach (var row in _columnRows) { row.Refresh(); }
    }

    private bool NeedsInspectorLayoutRefresh() =>
        _themeRow is { NeedsRefresh: true } ||
        _visibleRow is { NeedsRefresh: true } ||
        _allowDropRow is { NeedsRefresh: true } ||
        _inputEligibilityRows.Any(static row => row.NeedsRefresh) ||
        _tabIndexRow is { NeedsRefresh: true } ||
        _placementInspector is { NeedsRefresh: true } ||
        _buttonStyleRow is { NeedsRefresh: true } || _cursorRow is { NeedsRefresh: true } ||
        _iconRows.Any(static row => row.NeedsRefresh) ||
        _thicknessRows.Any(static row => row.NeedsRefresh) ||
        _colorRows.Any(static row => row.NeedsRefresh) ||
        _orientationRow is { NeedsRefresh: true } || _spacingRow is { NeedsRefresh: true } ||
        _imageSizingRow is { NeedsRefresh: true } ||
        _selectionBoundaryRow is { NeedsRefresh: true } ||
        _alignmentRows.Any(static row => row.NeedsRefresh) ||
        _geometryReadout is { NeedsRefresh: true } || _geometryRows.Any(static row => row.NeedsRefresh) ||
        _gridRows.Any(static row => row.NeedsRefresh) ||
        _gridSeparatorsRow is { NeedsRefresh: true } ||
        _gridCellReadout is { NeedsRefresh: true } || _gridCellRows.Any(static row => row.NeedsRefresh) ||
        _chartConfigurationRow is { NeedsRefresh: true } || NeedsSettledOwnerReadout();

    private bool NeedsSettledOwnerReadout() =>
        _scrollViewReadout is { NeedsRefresh: true } || _crossAlignmentReadout is { NeedsRefresh: true } ||
        _textAreaLinesGeometry is { NeedsRefresh: true } || _passwordReadout is { NeedsRefresh: true } ||
        _virtualReadout is { NeedsRefresh: true } ||
        _columnRows.Any(static row => row.NeedsRefresh);

    private void FocusAfterAnchorRetires()
    {
        if (_placementInspector?.FocusDock() != true) { _ = _controlSelector.Focus(); }
    }

    private sealed class PlacementInspector : InspectorColumns
    {
        private static readonly Edges[] _dockChoices = [Edges.None, Edges.Left, Edges.Top, Edges.Right, Edges.Bottom, Edges.Fill];
        private readonly DesignerSession _session;
        private readonly Control _control;
        private readonly StackPanel _section;
        private readonly InspectorChoiceField _dock = new() { Name = "PropertyDock", HorizontalAlignment = Alignment.Start };
        private readonly MenuItem _defaultDock;
        private readonly InspectorValueMode _anchorMode;
        private readonly StackPanel _anchorRow;
        private readonly AnchorDiagram _diagram;
        private PlacementState _displayed;
        private PlacementState? _dockInvocation;

        internal PlacementInspector(DesignerSession session, Control control, StackPanel section)
        {
            _session = session;
            _control = control;
            _section = section;
            _dock.OpenChoices = OpenDock;
            _diagram = new(CommitEdge);
            foreach (Edges choice in _dockChoices)
            {
                var command = new MenuItem(choice.ToString()) { Name = "DockChoice" + choice };
                command.Click += (_, _) =>
                {
                    if (_dockInvocation is { } expected) { Commit(_dockMember, expected, choice); }
                    _dockInvocation = null;
                    return default;
                };
                _dock.Choices.Controls.Add(command);
            }
            _defaultDock = AddDefaultChoice(_dock, "Default docking", ChooseDefaultDock);
            _anchorMode = new(nameof(Control.Anchor), "Default anchors")
            {
                Change = inherit =>
                {
                    Commit(_anchorMember, _displayed, inherit ? null : _displayed.Anchor);
                    return default;
                },
            };
            var anchors = new InspectorColumns { Name = "AnchorPlacement" };
            anchors.AddRow("Anchor", _diagram, _anchorMode);
            _anchorRow = anchors;
            AddRow("Dock", _dock);
            Controls.Add(_anchorRow);
            RefreshCore(ReadState());
        }

        internal bool NeedsRefresh => _displayed != ReadState();

        private bool HasAnchorFocus
        {
            get
            {
                for (var control = _session._companion.FocusedControl; control is not null; control = control.Parent)
                {
                    if (control == _anchorRow) { return true; }
                }
                return false;
            }
        }

        internal bool FocusDock() => _dock.Focus();

        internal void Refresh()
        {
            if (IsCurrent) { RefreshCore(ReadState()); }
        }

        private bool IsCurrent => ReferenceEquals(_session._placementInspector, this) &&
            _session.IsInspectorControlCurrent(_control, this, _section);

        private PlacementState ReadState() => new(_control.Parent, _control.Attachment, _control.Dock, _control.Anchor,
            ((IDesignValue)_dockMember).TryReadDeclared(_control, out _),
            ((IDesignValue)_anchorMember).TryReadDeclared(_control, out _), _session.CanDock(_control));

        private void RefreshCore(PlacementState state)
        {
            bool focusAnchor = !state.CanAnchor && HasAnchorFocus;
            _displayed = state;
            _dock.Text = state.DockDeclared ? state.Dock.ToString() : $"{state.Dock} (default)";
            _dock.Enabled = state.Eligible;
            _defaultDock.Checked = !state.DockDeclared;
            _anchorMode.Observe(state.AnchorDeclared);
            for (int index = 0; index < _dockChoices.Length; index++)
            {
                ((MenuItem)_dock.Choices.Controls[index]).Checked = state.DockDeclared && _dockChoices[index] == state.Dock;
            }
            _diagram.SetEdges(state.Anchor);
            _anchorRow.Visible = state.CanAnchor;
            if (IsCurrent) { _session.RefreshResizeGrips(); }
            if (focusAnchor) { _session.FocusAfterAnchorRetires(); }
        }

        private ValueTask OpenDock(InvocationContext invocation)
        {
            if (!IsCurrent || !_displayed.Eligible || _displayed != ReadState())
            {
                Refresh();
                return default;
            }
            _dockInvocation = _displayed;
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_dock.Choices, _dock, keyboard, invocation);
            if (!result.IsSuccess)
            {
                _dockInvocation = null;
                _session._status.Text = result.Error.Message;
            }
            return default;
        }

        private void CommitEdge(Edges edge, bool enabled)
        {
            var next = enabled ? _displayed.Anchor | edge : _displayed.Anchor & ~edge;
            Commit(_anchorMember, _displayed, next);
        }

        private ValueTask ChooseDefaultDock()
        {
            var invoked = _dockInvocation;
            _dockInvocation = null;
            if (invoked is { } expected) { Commit(_dockMember, expected, null); }
            return default;
        }

        private void Commit(DesignMember member, PlacementState expected, Edges? edges)
        {
            bool anchor = ReferenceEquals(member, _anchorMember);
            if (!IsCurrent || expected.Parent is not { } parent || expected != ReadState() ||
                !(anchor ? expected.CanAnchor : expected.Eligible))
            {
                Refresh();
                return;
            }
            var entry = (IDesignValue)member;
            try
            {
                var before = _session.Snapshot(_control, member, entry);
                _session.VerifyAuthoringOwner(_control);
                if (edges is { } value) { entry.SetValue(_control, value); }
                else { entry.Reset(_control); }
                if (!IsCurrent || _control.Parent != parent || _control.Attachment != expected.Attachment) { return; }
                _session.RecordValueEdit(before, placementParent: parent);
                _session._status.Text = string.Empty;
            }
            catch (Exception failure) when (failure is ArgumentException or InvalidOperationException)
            {
                if (IsCurrent) { _session._status.Text = failure.Message; }
            }
            finally { Refresh(); }
        }

        private readonly record struct PlacementState(Control? Parent, int Attachment, Edges Dock, Edges Anchor,
            bool DockDeclared, bool AnchorDeclared, bool Eligible)
        {
            internal bool CanAnchor => Eligible && Dock == Edges.None;
        }
    }

    private sealed class InspectorChoiceField : ComboBox
    {
        internal Menu Choices { get; } = new();
        internal Func<InvocationContext, ValueTask>? OpenChoices { get; set; }

        internal override ValueTask ToggleChoices(InvocationContext invocation) =>
            !new PopupOpener(this).TryToggle(invocation) && Focus() ? OpenChoices?.Invoke(invocation) ?? default : default;

        protected override ValueTask OnKeyDown(KeyEventArgs args)
        {
            if (args.Handled) { return default; }
            if (args.Modifiers == KeyModifiers.None && args.Key is Key.Enter or Key.NumpadEnter or Key.Space)
            {
                args.Handled = true;
                return args.IsRepeat ? default : ToggleChoices(args.Invocation);
            }

            return base.OnKeyDown(args);
        }

        protected override void Dispose(bool disposing)
        {
            try { if (disposing) { Choices.Dispose(); } }
            finally { base.Dispose(disposing); }
        }
    }

    private sealed class MenuCommandButton : Button
    {
        internal Menu Choices { get; } = new();
        internal Func<InvocationContext, ValueTask>? OpenChoices { get; set; }

        protected override ValueTask OnPointerDown(PointerEventArgs args)
        {
            if (args.Handled || args.Button != PointerButton.Left) { return base.OnPointerDown(args); }
            var invocation = args.Invocation;
            args.Handled = true;
            return OpenFromActivation(invocation);
        }

        protected override ValueTask OnKeyDown(KeyEventArgs args)
        {
            if (args.Handled || args.Modifiers != KeyModifiers.None || args.Key is not (Key.Enter or Key.NumpadEnter or Key.Space))
            {
                return base.OnKeyDown(args);
            }
            args.Handled = true;
            return args.IsRepeat ? default : OpenFromActivation(args.Invocation);
        }

        protected override ValueTask OnClick(ActivationEventArgs args) => OpenFromActivation(args.Invocation);

        private ValueTask OpenFromActivation(InvocationContext invocation) =>
            !new PopupOpener(this).TryToggle(invocation) && Focus() ? OpenChoices?.Invoke(invocation) ?? default : default;

        protected override void Dispose(bool disposing)
        {
            try { if (disposing) { Choices.Dispose(); } }
            finally { base.Dispose(disposing); }
        }
    }
}
