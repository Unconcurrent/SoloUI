using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _splitFixedPaneMember =
        SplitView.DesignInfo.Members.Single(member => member.Name == nameof(SplitView.FixedPane));
    private static readonly DesignMember _splitPositionMember =
        SplitView.DesignInfo.Members.Single(member => member.Name == nameof(SplitView.SplitterPosition));
    private readonly List<ISplitViewRow> _splitViewRows = [];

    private bool TryAddSplitViewRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not SplitView split) { return false; }
        bool position = ReferenceEquals(member, _splitPositionMember);
        if (!position && !ReferenceEquals(member, _splitFixedPaneMember)) { return false; }
        if (!position && _catalog.UsesStockFixedPaneEditor)
        {
            _splitViewRows.Add(new FixedPaneRow(this, split, entry, section));
            return true;
        }

        try
        {
            var editor = position && _catalog.UsesStockSingleEditor
                ? null : _catalog.CreateEditor(entry.ValueType, SplitInitialValue(split, entry, position), false);
            _splitViewRows.Add(new SplitDraftRow(this, split, member, entry, section, position, editor));
        }
        catch (ArgumentException failure) { section.Controls.Add(new Label { Text = member.Name + ": " + failure.Message }); }
        return true;
    }

    private static object? SplitInitialValue(SplitView split, IDesignValue entry, bool position) =>
        position && split.ReadDesignSplitter().Declaration is float raw ? raw : entry.Read(split);

    private void OnInspectorSplitViewChanged(SplitView split)
    {
        foreach (var row in _splitViewRows) { row.RefreshOwner(split); }
    }

    private SplitBasis ReadSplitBasis(SplitView view, DesignMember member, bool position) =>
        new(position ? view.DesignPositionRevision : view.DesignFixedPaneRevision, _document.Declaration(view, member));

    private bool EditSplitPolicy(SplitView view, IDesignValue entry, Control row, StackPanel section,
        Action<string> showError, FixedPane? value, int attachment)
    {
        if (view.Attachment != attachment) { showError(_retiredObjectMessage); return false; }
        bool accepted = EditValue(view, _splitFixedPaneMember, entry, row, section, showError, () =>
        {
            if (value is FixedPane pane) { entry.SetValue(view, pane); }
            else { entry.Reset(view); }
        }, ownerAttachment: attachment);
        if (accepted) { OnInspectorSplitViewChanged(view); }
        return accepted;
    }

    private bool EditSplitPosition(SplitView split, float? request, int attachment, Func<bool> isCurrent, Action<string> showError)
    {
        try
        {
            VerifySplitPositionOwner(split, attachment, isCurrent);
            var before = ReadSplitCheckpoint(split);
            int externalRevision = split.DesignExternalPositionRevision;
            split.SetDesignSplitter(request);
            VerifySplitPositionOwner(split, attachment, isCurrent);
            if (split.DesignExternalPositionRevision != externalRevision || split.ReadDesignSplitter().Declaration != request ||
                _document.Declaration(split, _splitPositionMember) != before.Saved)
            {
                throw new StaleHistoryException("The application changed the splitter request during the edit.");
            }
            SaveSplitPosition(split, request is float raw ? new(split, _splitPositionMember, raw) : null);
            var after = ReadSplitCheckpoint(split);
            if (before != after)
            {
                var replay = new SplitPositionHistory(split, attachment, externalRevision, before, after);
                RecordEdit(session => replay.Replay(session, forward: false), session => replay.Replay(session, forward: true));
            }
            showError(string.Empty);
            return true;
        }
        catch (Exception failure) when (failure is ArgumentException or InvalidOperationException)
        {
            if (isCurrent()) { showError(failure.Message); }
            return false;
        }
    }

    private void VerifySplitPositionOwner(SplitView split, int attachment, Func<bool>? isCurrent = null)
    {
        VerifyHistoryOwner(split, _splitPositionMember);
        if (split.Attachment != attachment || isCurrent?.Invoke() == false)
        {
            throw new StaleHistoryException(_retiredObjectMessage);
        }
    }

    private SplitCheckpoint ReadSplitCheckpoint(SplitView split) =>
        new(split.ReadDesignSplitter(), _document.Declaration(split, _splitPositionMember));

    private void SaveSplitPosition(SplitView split, DesignDeclaration? declaration)
    {
        _document.Restore(split, _splitPositionMember, declaration);
        OnInspectorSplitViewChanged(split);
    }

    private readonly record struct SplitBasis(int Revision, DesignDeclaration? Saved);

    private readonly record struct SplitCheckpoint(SplitView.DesignSplitterPosition Position, DesignDeclaration? Saved);

    private sealed class SplitPositionHistory(SplitView view, int attachment, int externalRevision,
        SplitCheckpoint before, SplitCheckpoint after)
    {
        private SplitCheckpoint _before = before;
        private SplitCheckpoint _after = after;

        internal void Replay(DesignerSession session, bool forward)
        {
            var expected = forward ? _before : _after;
            var desired = forward ? _after : _before;
            session.VerifySplitPositionOwner(view, attachment);
            var current = session.ReadSplitCheckpoint(view);
            if (view.DesignExternalPositionRevision != externalRevision ||
                current.Position.Declaration != expected.Position.Declaration || current.Saved != expected.Saved)
            {
                throw new StaleHistoryException("The splitter has moved or its saved request changed.");
            }
            view.RestoreDesignSplitter(desired.Position);
            session.VerifySplitPositionOwner(view, attachment);
            if (view.DesignExternalPositionRevision != externalRevision || view.ReadDesignSplitter() != desired.Position ||
                session._document.Declaration(view, _splitPositionMember) != current.Saved)
            {
                throw new StaleHistoryException("The application changed the splitter request during replay.");
            }
            session.SaveSplitPosition(view, desired.Saved);
            // Geometry may have settled or resized since the original edit. Keep the intent just left for the reverse step.
            if (forward) { _before = current; }
            else { _after = current; }
        }
    }

    private interface ISplitViewRow
    {
        void RefreshOwner(SplitView split);
    }
}
