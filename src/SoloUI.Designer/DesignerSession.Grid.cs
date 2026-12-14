using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _gridColumns = Grid.DesignInfo.Members.Single(member => member.Name == nameof(Grid.Columns));
    private static readonly DesignMember _gridWidths = Grid.DesignInfo.Members.Single(member => member.Name == nameof(Grid.ColumnWidths));
    private static readonly DesignMember _gridHeights = Grid.DesignInfo.Members.Single(member => member.Name == nameof(Grid.RowHeights));
    private readonly List<IGridRow> _gridRows = [];

    private bool TryAddGridRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not Grid grid) { return false; }
        if (ReferenceEquals(member, _gridColumns) && _catalog.UsesStockIntegerEditor)
        {
            _gridRows.Add(new GridRow<int>(this, grid, member, entry, section, new GridCountDraft(member.Name),
                static (a, b) => a == b, () => grid.ColumnWidths.Count > 1
                    ? $"Keep at least {grid.ColumnWidths.Count} columns for these widths." : string.Empty));
            return true;
        }
        if (!IsGridTrackMember(member) || !_catalog.UsesStockGridTracksEditor) { return false; }
        bool widths = ReferenceEquals(member, _gridWidths);
        var draft = new GridTracksDraft(member.Name, widths ? GridLength.Share() : GridLength.Auto);
        _gridRows.Add(new GridRow<IReadOnlyList<GridLength>>(this, grid, member, entry, section, draft,
            SameTracks, () => TrackFeedback(grid, widths)));
        return true;
    }

    private static bool IsGridTrackMember(DesignMember member) =>
        ReferenceEquals(member, _gridWidths) || ReferenceEquals(member, _gridHeights);

    private static bool SameTracks(object? left, object? right) => ReferenceEquals(left, right) ||
        left is IReadOnlyList<GridLength> a && right is IReadOnlyList<GridLength> b && a.SequenceEqual(b);

    private static string? GridHistoryProblem(ValueSnapshot next)
    {
        if (next.Instance is not Grid grid) { return null; }
        if (ReferenceEquals(next.Member, _gridColumns) &&
            (next.HasLiveDeclaration ? (int)next.LiveValue! : 1) < grid.ColumnWidths.Count)
        {
            return "The restored column count cannot hold the current width tracks.";
        }
        if (ReferenceEquals(next.Member, _gridWidths) && next.HasLiveDeclaration &&
            next.LiveValue is IReadOnlyList<GridLength> widths && widths.Count > grid.Columns)
        {
            return "The restored width tracks exceed the current column count.";
        }
        return null;
    }

    private static string TrackFeedback(Grid grid, bool widths)
    {
        if (widths)
        {
            return grid.ColumnWidths.Count == 0 ? "Columns share the available width."
                : grid.ColumnWidths.Count < grid.Columns ? "Other columns share the remaining width."
                : "Each column uses the width set below.";
        }
        if (grid.RowHeights.Count == 0) { return "Rows fit their contents."; }
        return grid.HasArrangedTracks && grid.RowHeights.Count > grid.ArrangedRows.Length
            ? "Extra heights apply when more rows are added." : "Other rows fit their contents.";
    }

    private interface IGridRow
    {
        bool NeedsRefresh { get; }
        void Refresh();
    }

    private sealed class GridRow<T> : StackPanel, IGridRow
    {
        private readonly DesignerSession _session;
        private readonly Grid _grid;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly GridDraft<T> _draft;
        private readonly PropertyEditor _binding;
        private readonly InspectorValueMode _mode;
        private readonly Func<T, T, bool> _equal;
        private readonly Func<string> _feedback;
        private readonly Label _arranged = new() { Wrapping = Text.TextWrapping.Wrap };
        private Basis _observed;
        private Basis _accepted;
        private FeedbackBasis _shown;
        private int _request;

        internal GridRow(DesignerSession session, Grid grid, DesignMember member, IDesignValue entry, StackPanel section,
            GridDraft<T> draft, Func<T, T, bool> equal, Func<string> feedback)
        {
            _session = session;
            _grid = grid;
            _member = member;
            _entry = entry;
            _section = section;
            _draft = draft;
            draft.ErrorName = "Error" + member.Name;
            _binding = new CellPropertyEditor<T>(new(this, draft), liveText: false, draftRevision: null);
            _equal = equal;
            _feedback = feedback;
            _mode = new(member.Name, "Default") { Change = useDefault => useDefault ? Reset() : ApplyAsync() };
            session.BindInspectorCompletion(draft, ApplyAsync,
                () => draft.Window?.FocusedControl is TextField or ComboBox,
                () => { _request++; Present(Read(), accept: true); }, dirty: () => _draft.IsDirty);
            _arranged.Name = "Arranged" + member.Name;
            Controls.Add(new Label
            {
                Text = member.Name switch
                {
                    nameof(Grid.ColumnWidths) => "Column widths",
                    nameof(Grid.RowHeights) => "Row heights",
                    _ => member.Name,
                },
            });
            Controls.Add(_arranged);
            Controls.Add(draft);
            Controls.Add(_mode);
            section.Controls.Add(this);
            Present(Read(), accept: true);
            ShowFeedback();
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_grid, this, _section);
        public bool NeedsRefresh => IsCurrent && (!Same(_observed, Read()) || _shown != CurrentFeedback);
        private Basis Read() => new((T)_entry.Read(_grid)!, _entry.TryReadDeclared(_grid, out _), _grid.Attachment);
        private bool Same(Basis a, Basis b) => a.Declared == b.Declared && a.Attachment == b.Attachment && _equal(a.Value, b.Value);
        private FeedbackBasis CurrentFeedback => new(_grid.ArrangedTrackVersion, _grid.Columns, _grid.ColumnWidths.Count,
            _grid.RowHeights.Count, _grid.IsVisibleInTree);

        public void Refresh()
        {
            if (!IsCurrent) { return; }
            var now = Read();
            if (!Same(now, _observed)) { Present(now, accept: !_draft.IsDirty); }
            if (_shown != CurrentFeedback) { ShowFeedback(); }
        }

        private void ShowFeedback()
        {
            _shown = CurrentFeedback;
            _arranged.Text = _feedback();
            _arranged.Visible = _arranged.Text.Length != 0 &&
                !(_session._hostedMemberFilter is not null && _session.HostedInspectorCompact);
        }

        private void Present(Basis now, bool accept)
        {
            _observed = now;
            _mode.Observe(now.Declared);
            if (!accept) { return; }
            _accepted = now;
            _draft.Value = now.Value;
        }

        private async ValueTask ApplyAsync()
        {
            int request = ++_request;
            if (!_session.CanEdit(_grid, _binding, _section)) { return; }
            var now = Read();
            if (!Same(now, _accepted))
            {
                _accepted = now;
                Present(now, accept: !_draft.IsDirty);
                _draft.ErrorText = "The live value changed. Review the value and press Enter again.";
                return;
            }

            await _session.ApplyAsync(_grid, _member, _entry, _binding, _section, () => request == _request, AcceptDraft);
        }

        private void AcceptDraft()
        {
            _accepted = Read();
            Present(_accepted, accept: false);
            _draft.Accept(_accepted.Value);
        }

        private ValueTask Reset()
        {
            _request++;
            if (_session.EditValue(_grid, _member, _entry, _binding, _section, () => _entry.Reset(_grid)))
            {
                Present(Read(), accept: true);
            }
            return default;
        }

        private readonly record struct Basis(T Value, bool Declared, int Attachment);
        private readonly record struct FeedbackBasis(int Version, int Columns, int Widths, int Heights, bool Visible);
    }
}
