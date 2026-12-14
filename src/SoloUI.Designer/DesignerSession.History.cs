using System.Drawing;
using System.Runtime.CompilerServices;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly ConditionalWeakTable<WindowHost, History> _histories = new();
    private readonly History _history;
    private readonly Button _undoButton = new() { Text = "Undo", Style = ButtonStyle.Ghost };
    private readonly Button _redoButton = new() { Text = "Redo", Style = ButtonStyle.Ghost };
    private TextEdit? _textEdit;

    private Stack<EditOperation> Undo => _history.Undo;
    private Stack<EditOperation> Redo => _history.Redo;

    private StackPanel BuildHistoryBar()
    {
        _undoButton.Click += (_, _) => ReplayDocumentHistory(forward: false);
        _redoButton.Click += (_, _) => ReplayDocumentHistory(forward: true);
        _companion.Shortcuts.Add(new Shortcut(Key.Z, KeyModifiers.Primary), (_, _) => ReplayDocumentHistory(forward: false));
        _companion.Shortcuts.Add(new Shortcut(Key.Z, KeyModifiers.Primary | KeyModifiers.Shift),
            (_, _) => ReplayDocumentHistory(forward: true));
        UpdateHistoryButtons();
        return new StackPanel { Dock = Edges.Top, Orientation = Orientation.Horizontal, Controls = [_undoButton, _redoButton] };
    }

    private ValueTask RouteDocumentKey(KeyEventArgs key)
    {
        if (!key.IsDown || key.IsRepeat) { return default; }
        if (SelectionCommand(key)) { return default; }
        var primary = Shortcut.PrimaryModifier;
        return (key.Key, key.Modifiers) switch
        {
            (Key.C, var modifiers) when modifiers == primary && FinishBeforeDocumentCommand() => CopySelection(false),
            (Key.X, var modifiers) when modifiers == primary && FinishBeforeDocumentCommand() => CopySelection(true),
            (Key.V, var modifiers) when modifiers == primary && FinishBeforeDocumentCommand() => PasteSelection(),
            (Key.Delete, KeyModifiers.None) => DeleteDocumentSelection(),
            (Key.Z, var modifiers) when modifiers == primary => ReplayDocumentHistory(forward: false),
            (Key.Z, var modifiers) when modifiers == (primary | KeyModifiers.Shift) => ReplayDocumentHistory(forward: true),
            _ => HandleRevealKey(key),
        };
    }

    private bool FinishBeforeDocumentCommand() => IsActive && _selectionDrag is null && _layout?.Gesture.IsActive != true &&
        _revealPress?.Gesture.IsActive != true && _splitDividerPress?.Gesture.IsActive != true &&
        _viewportBarPress?.Gesture.IsActive != true && _toolboxPress is null && TryFinishInspectorDrafts();

    private ValueTask ReplayDocumentHistory(bool forward)
    {
        if (!FinishBeforeDocumentCommand()) { return default; }
        return forward ? Replay(Redo, Undo, forward: true) : Replay(Undo, Redo, forward: false);
    }

    private ValueTask DeleteDocumentSelection() => _selected != _original && FinishBeforeDocumentCommand()
        ? DeleteSelection() : default;

    private void UpdateHistoryButtons()
    {
        _undoButton.Enabled = Undo.Count != 0;
        _redoButton.Enabled = Redo.Count != 0;
    }

    private ValueSnapshot Snapshot(object instance, DesignMember member, IDesignValue entry) =>
        new(instance, member, entry, _document.Declaration(instance, member),
            entry.TryReadDeclared(instance, out var value), value);

    private static bool SameValueSnapshot(ValueSnapshot left, ValueSnapshot right)
    {
        if (ReferenceEquals(left.Member, _themeMember)) { return SameMemberSnapshot(left, right, ReferenceEquals); }
        if (ReferenceEquals(left.Member, _comboItemsMember)) { return SameMemberSnapshot(left, right, SameItemValues); }
        if (left.Instance is BarChart && left.Member.Name == nameof(BarChart.Bars))
        {
            return SameMemberSnapshot(left, right, static (a, b) =>
                ReferenceEquals(a, b) || a is IReadOnlyList<BarChartItem> x && b is IReadOnlyList<BarChartItem> y && x.SequenceEqual(y));
        }
        return IsGridTrackMember(left.Member) ? SameMemberSnapshot(left, right, SameTracks) : left == right;
    }

    private static bool SameMemberSnapshot(ValueSnapshot left, ValueSnapshot right, Func<object?, object?, bool> equals) =>
        ReferenceEquals(left.Instance, right.Instance) && ReferenceEquals(left.Member, right.Member) &&
        left.HasLiveDeclaration == right.HasLiveDeclaration &&
        equals(left.Declaration?.Value, right.Declaration?.Value) &&
        (!left.HasLiveDeclaration || equals(left.LiveValue, right.LiveValue));

    private void RecordEdit(Action<DesignerSession> undo, Action<DesignerSession> redo, bool placementOnly = false,
        PopupMenuHeightHistory? popupHeight = null)
    {
        if (!IsActive) { return; }
        CancelPopupHeightHistory();
        _textEdit = null;
        if (_compound is { } edits)
        {
            edits.Add(new(undo, redo, placementOnly, popupHeight));
            return;
        }
        Undo.Push(new(undo, redo, placementOnly, popupHeight));
        Redo.Clear();
        UpdateHistoryButtons();
        ScheduleOutput();
    }

    private void RecordValueEdit(ValueSnapshot before, Control? liveEditor = null, Control? placementParent = null,
        HostedTextLifetime? hosted = null, SizeF? hostedSizeBefore = null)
    {
        VerifyAuthoringOwner(before.Instance, before.Member);
        _document.Record(before.Instance, before.Member, before.Entry);
        var after = Snapshot(before.Instance, before.Member, before.Entry);
        if (TryRecordHostedSize(before, after, hostedSizeBefore)) { return; }
        if (!SameValueSnapshot(before, after))
        {
            int epoch = _companion.OwnSurface.FocusEpoch;
            before = CoalesceLiveEdit(before, liveEditor, epoch);
            if (!SameValueSnapshot(before, after))
            {
                int? ownerAttachment = HistoryMemberAttachment(before.Instance, before.Member);
                var menuValue = ReadMenuValueDraft(before.Instance, before.Member);
                RecordEdit(session => session.RestoreValue(after, before, placementParent, hosted, ownerAttachment, menuValue),
                    session => session.RestoreValue(before, after, placementParent, hosted, ownerAttachment, menuValue),
                    placementOnly: placementParent is not null);
                _textEdit = liveEditor is { IsFocused: true } ? new(liveEditor, epoch, before, after) : null;
            }
            else
            {
                _textEdit = null;
                UpdateHistoryButtons();
                ScheduleOutput();
            }
        }
    }

    private ValueSnapshot CoalesceLiveEdit(ValueSnapshot before, Control? editor, int epoch)
    {
        if (editor is not { IsFocused: true } || _textEdit is not { } group ||
            !ReferenceEquals(group.Editor, editor) || group.Epoch != epoch || !SameValueSnapshot(group.After, before))
        {
            return before;
        }
        _ = Undo.Pop();
        return group.Before;
    }

    private ValueTask HandleLiveTextHistory(KeyEventArgs args)
    {
        var primary = Shortcut.PrimaryModifier;
        if (args.Handled || args.Key != Key.Z ||
            (args.Modifiers != primary && args.Modifiers != (primary | KeyModifiers.Shift)))
        {
            return default;
        }

        args.Handled = true;
        if (args.IsRepeat) { return default; }
        return (args.Modifiers & KeyModifiers.Shift) != 0
            ? Replay(Redo, Undo, forward: true) : Replay(Undo, Redo, forward: false);
    }

    private void RestoreValue(ValueSnapshot expected, ValueSnapshot next, Control? placementParent = null,
        HostedTextLifetime? hosted = null, int? ownerAttachment = null, MenuValueDraft? menuValue = null)
    {
        VerifyHistoryOwner(expected.Instance, expected.Member);
        if (ownerAttachment is int attachment && expected.Instance is Control owner && owner.Attachment != attachment)
        {
            throw new StaleHistoryException(_retiredObjectMessage);
        }
        if (!HasCurrentHostedTextLifetime(expected.Instance, expected.Member, hosted))
        {
            throw new StaleHistoryException(_retiredHostedTextMessage);
        }
        if (placementParent is not null && expected.Instance is Control control &&
            (control.Parent != placementParent || ReferenceEquals(expected.Member, _anchorMember) && !CanPosition(control)))
        {
            throw new StaleHistoryException("The placement context changed outside the designer.");
        }
        if (!SameValueSnapshot(Snapshot(expected.Instance, expected.Member, expected.Entry), expected))
        {
            throw new StaleHistoryException("The property changed outside the designer.");
        }
        if ((GridHistoryProblem(next) ?? GridCellHistoryProblem(next)) is { } problem)
        {
            throw new StaleHistoryException(problem);
        }
        Restore(next, menuValue, hosted);
    }

    private static int? HistoryMemberAttachment(object owner, DesignMember member) =>
        owner is Control control && (ReferenceEquals(member, _imageSizingMember) || IsProgressMember(member) ||
            IsScrollViewMember(member) || ReferenceEquals(member, _splitFixedPaneMember) || ReferenceEquals(member, _tabCanCloseMember) ||
            ReferenceEquals(member, _crossAlignmentMember) || ReferenceEquals(member, _passwordMember) ||
            IsVirtualGridMember(member) || IsPopupPolicyMember(member))
            ? control.Attachment : null;

    private void VerifyHistoryOwner(object instance, DesignMember? member = null)
    {
        if (!IsActive || !IsLiveMemberOwner(instance, member)) { throw new StaleHistoryException(_retiredObjectMessage); }
    }

    private void Restore(ValueSnapshot state, MenuValueDraft? menuValue = null, HostedTextLifetime? hosted = null)
    {
        VerifyAuthoringOwner(state.Instance, state.Member);
        if (menuValue is not null)
        {
            if (!IsCurrentMenuValue(menuValue)) { throw new StaleHistoryException(_retiredObjectMessage); }
            ChangeMenuValue(menuValue, state.Entry, state.LiveValue, reset: !state.HasLiveDeclaration);
        }
        else if (ReferenceEquals(state.Member, _selectionModeMember) && state.Instance is ItemView view)
        {
            ChangeSelectionMode(view, state.Entry, state.HasLiveDeclaration ? (SelectionMode?)state.LiveValue : null);
        }
        else if (state.Instance is ProgressBar progress && IsProgressMember(state.Member))
        {
            if (!ChangeProgress(progress, state.Member, state.Entry, state.LiveValue, reset: !state.HasLiveDeclaration))
            {
                throw new StaleHistoryException(_progressSupersededMessage);
            }
        }
        else if (state.Instance is ScrollView viewOwner && IsScrollViewMember(state.Member))
        {
            ChangeScrollViewValue(viewOwner, state.Member, state.Entry, state.LiveValue, reset: !state.HasLiveDeclaration);
        }
        else if (state.Instance is StackPanel stack && ReferenceEquals(state.Member, _crossAlignmentMember))
        {
            ChangeCrossAlignment(stack, state.Entry, (Alignment?)state.LiveValue, reset: !state.HasLiveDeclaration);
        }
        else if (state.Instance is TextBox field && ReferenceEquals(state.Member, _passwordMember))
        {
            ChangePassword(field, state.Entry, state.HasLiveDeclaration ? (bool?)state.LiveValue : null);
        }
        else if (state.Instance is VirtualGridView grid && IsVirtualGridMember(state.Member))
        {
            ChangeVirtualGridRequest(grid, state.Member, state.Entry, state.HasLiveDeclaration ? state.LiveValue : null);
        }
        else { RestoreOtherValue(state, hosted); }
        VerifyAuthoringOwner(state.Instance, state.Member);
        _document.Restore(state.Instance, state.Member, state.Declaration);
        RefreshSelectionName(state.Instance);
    }

    private void RestoreOtherValue(ValueSnapshot state, HostedTextLifetime? hosted)
    {
        if (state.Instance is TreeNode node && ReferenceEquals(state.Member, _hasChildrenMember))
        {
            ChangeHasChildren(node, state.Entry, state.HasLiveDeclaration ? (bool?)state.LiveValue : null);
            if (!HasCurrentHostedTextLifetime(node, state.Member, hosted))
            {
                throw new StaleHistoryException(_retiredHostedTextMessage);
            }
        }
        else if (state.Instance is TableColumn column && GetColumnSetting(state.Member) is { } setting)
        {
            ChangeColumn(column, setting, state.Entry, state.LiveValue, reset: !state.HasLiveDeclaration);
            if (!HasCurrentHostedTextLifetime(column, state.Member, hosted))
            {
                throw new StaleHistoryException(_retiredHostedTextMessage);
            }
        }
        else if (state.Instance is Popup popup && IsPopupPolicyMember(state.Member))
        {
            ChangePopupPolicy(popup, state.Member, state.Entry, state.HasLiveDeclaration ? state.LiveValue : null);
        }
        else if (state.HasLiveDeclaration) { state.Entry.SetValue(state.Instance, state.LiveValue); }
        else { state.Entry.Reset(state.Instance); }
    }

    private ValueTask Replay(Stack<EditOperation> from, Stack<EditOperation> to, bool forward)
    {
        _textEdit = null;
        if (_pendingPopupHeightHistory is null && IsActive && from.TryPeek(out var edit) &&
            !TryQueuePopupHeightHistory(from, to, edit, forward))
        {
            _ = ReplayHistoryEntry(from, to, edit, forward);
        }
        return default;
    }

    private bool ReplayHistoryEntry(Stack<EditOperation> from, Stack<EditOperation> to, EditOperation edit, bool forward,
        Action? confirmedPopupReplay = null)
    {
        _status.Text = string.Empty;
        _hostedRestoreDepth++;
        try
        {
            if (confirmedPopupReplay is not null) { confirmedPopupReplay(); }
            else if (forward) { edit.Redo(this); }
            else { edit.Undo(this); }
        }
        catch (StaleHistoryException failure) when (confirmedPopupReplay is null)
        {
            if (IsActive && from.TryPeek(out var current) && current == edit)
            {
                _ = from.Pop();
                UpdateHistoryButtons();
                _status.Text = failure.Message + " This history entry was skipped.";
            }
            return false;
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            if (IsActive) { _status.Text = failure.Message; }
            return false;
        }
        finally
        {
            _hostedRestoreDepth--;
            foreach (var observer in _hostedChecks) { observer.Refresh(); }
        }
        if (!IsActive || !from.TryPeek(out var top) || top != edit) { return false; }
        _ = from.Pop();
        to.Push(edit);
        if (edit.PlacementOnly && _placementInspector is { } placement) { placement.Refresh(); }
        else { RefreshAfterHistory(); }
        UpdateHistoryButtons();
        ScheduleOutput();
        return true;
    }

    private void RefreshAfterHistory()
    {
        string? focus = _companion.FocusedControl?.Name;
        Select(_selected ?? _original);
        if (!string.IsNullOrEmpty(focus)) { _ = _properties.Find<Control>(focus)?.Focus(); }
    }

    private sealed class History
    {
        internal Stack<EditOperation> Undo { get; } = new();
        internal Stack<EditOperation> Redo { get; } = new();
        internal Dictionary<TabPage, TabHistoryMembership> TabPages { get; } = new();
        internal ConditionalWeakTable<Popup, WindowPopupMembership> WindowPopups { get; } = new();
        internal ConditionalWeakTable<Control, WindowChildMembership> WindowChildren { get; } = new();
        internal object? Selection { get; set; }
        internal ConditionalWeakTable<TreeNode, TreeNodeLifetime> TreeNodes { get; } = new();
    }

    private sealed class StaleHistoryException(string message) : InvalidOperationException(message);

    private readonly record struct EditOperation(
        Action<DesignerSession> Undo, Action<DesignerSession> Redo, bool PlacementOnly, PopupMenuHeightHistory? PopupHeight);
    private readonly record struct TextEdit(Control Editor, int Epoch, ValueSnapshot Before, ValueSnapshot After);
    private readonly record struct ValueSnapshot(object Instance, DesignMember Member, IDesignValue Entry,
        DesignDeclaration? Declaration, bool HasLiveDeclaration, object? LiveValue);
}
