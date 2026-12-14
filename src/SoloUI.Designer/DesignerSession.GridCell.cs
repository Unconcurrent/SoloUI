using System.Drawing;
using System.Globalization;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private const string _gridCellRangeError = "The fixed row and row span exceed the Grid row range.";
    private readonly List<GridCellRow> _gridCellRows = [];
    private GridCellReadout? _gridCellReadout;

    private static bool IsGridCellMember(DesignMember member) =>
        member.Name is nameof(GridCell<Control>.Row) or nameof(GridCell<Control>.Column) or
            nameof(GridCell<Control>.RowSpan) or nameof(GridCell<Control>.ColumnSpan) &&
        GridCell<Control>.DesignInfo.Members.Contains(member);

    private bool TryAddGridCellRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not GridCell<Control> cell || !IsGridCellMember(member)) { return false; }
        bool index = entry.ValueType == typeof(int?);
        if (index ? !_catalog.UsesStockNullableIntegerEditor : !_catalog.UsesStockIntegerEditor) { return false; }
        _gridCellReadout ??= new(this, cell, section);
        _gridCellRows.Add(new(this, cell, member, entry, section, index));
        return true;
    }

    private static bool GridCellRowRequestIsValid(GridCell<Control> cell, DesignMember member, int? requested)
    {
        if (member.Name is not (nameof(GridCell<Control>.Row) or nameof(GridCell<Control>.RowSpan))) { return true; }
        int? row = member.Name == nameof(GridCell<Control>.Row) ? requested : cell.Row;
        int span = member.Name == nameof(GridCell<Control>.RowSpan) ? requested ?? 1 : cell.RowSpan;
        return row is null || GridLayout.RowFits(row.GetValueOrDefault(), span);
    }

    private static string? GridCellHistoryProblem(ValueSnapshot next) =>
        next.Instance is GridCell<Control> cell && IsGridCellMember(next.Member) &&
        !GridCellRowRequestIsValid(cell, next.Member, next.HasLiveDeclaration ? (int?)next.LiveValue : null)
            ? _gridCellRangeError : null;

    private sealed class GridCellRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly GridCell<Control> _cell;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly bool _index;
        private readonly NumericBox _field;
        private readonly InspectorValueMode _mode;
        private readonly Label _request;
        private Basis _live;
        private string _accepted = string.Empty;
        private int _revision;
        private int _draftRevision;

        internal GridCellRow(DesignerSession session, GridCell<Control> cell, DesignMember member, IDesignValue entry,
            StackPanel section, bool index)
        {
            _session = session;
            _cell = cell;
            _member = member;
            _entry = entry;
            _section = section;
            _index = index;
            _field = new(Step) { Name = "Property" + member.Name, VisibleCharacters = 12, Placeholder = index ? "Auto" : string.Empty };
            _request = new() { Name = "GridCellRequest" + member.Name };
            string title = member.Name switch
            {
                nameof(GridCell<Control>.ColumnSpan) => "Column span",
                nameof(GridCell<Control>.RowSpan) => "Row span",
                _ => member.Name,
            };
            Controls.Add(new Label { Text = title });
            Controls.Add(_request);
            Controls.Add(_field);
            _mode = new(member.Name, index ? "Auto" : "Default span") { Change = Commit };
            Controls.Add(_mode);
            session.BindInspectorCompletion(_field, () => Commit(reset: false), () => IsCurrent,
                () => { Refresh(); Accept(); }, dirty: () => _field.Text != _accepted);
            section.Controls.Add(this);
            Observe(Read());
            Accept();
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_cell, this, _section);
        internal bool NeedsRefresh => IsCurrent && Read() != _live;

        internal void Refresh()
        {
            if (!NeedsRefresh) { return; }
            Observe(Read());
            if (_field.Text == _accepted) { Accept(); }
        }

        private Basis Read() => new((int?)_entry.Read(_cell), _entry.TryReadDeclared(_cell, out _), _cell.Attachment);

        private void Observe(Basis current)
        {
            _live = current;
            _revision++;
            _mode.Observe(current.Declared);
            _request.Text = current.Declared ? "Explicit: " + Format(current.Value)
                : _index ? "Auto" : "Default: 1";
        }

        private void Accept(bool keepDraft = false)
        {
            _draftRevision = _revision;
            _accepted = InspectorDraftText.Accept(_field, Format(_live.Value), keepDraft);
            ShowError(string.Empty);
        }

        private ValueTask Commit(bool reset)
        {
            if (!_session.CanEdit(_cell, this, _section, ShowError)) { return default; }
            var current = Read();
            if (current != _live) { Observe(current); }
            int? value = _index ? null : 1;
            if (!reset)
            {
                if (_draftRevision != _revision)
                {
                    _draftRevision = _revision;
                    ShowError("The live placement request changed. Review the value and press Enter again.");
                    return default;
                }
                if (!TryReadDraft(out value)) { return default; }
            }
            if (!GridCellRowRequestIsValid(_cell, _member, value))
            {
                ShowError(_gridCellRangeError);
                return default;
            }
            if (_session.EditValue(_cell, _member, _entry, this, _section, ShowError, () =>
            {
                if (reset) { _entry.Reset(_cell); }
                else { _entry.SetValue(_cell, value); }
            }))
            {
                Observe(Read());
                Accept(keepDraft: !reset && value == _live.Value);
            }
            return default;
        }

        private bool TryReadDraft(out int? value)
        {
            value = null;
            string text = _field.Text;
            if (_index && string.IsNullOrWhiteSpace(text)) { return true; }
            if (!text.Contains('\0', StringComparison.Ordinal) &&
                int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) && number >= (_index ? 0 : 1))
            {
                value = number;
                return true;
            }
            ShowError(_index ? "Enter a whole index of zero or more, or leave it blank for Auto." : "Enter a whole span of at least one.");
            return false;
        }

        private static string Format(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

        private void Step(NumericBox field, int steps)
        {
            if (!TryReadDraft(out int? value)) { return; }
            field.Text = Math.Clamp((long)(value ?? 0) + steps, _index ? 0 : 1, int.MaxValue)
                .ToString(CultureInfo.InvariantCulture);
            ShowError(string.Empty);
        }

        private void ShowError(string message) => _field.ErrorText = message;

        private readonly record struct Basis(int? Value, bool Declared, int Attachment);
    }

    private sealed class GridCellReadout : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly GridCell<Control> _cell;
        private readonly StackPanel _section;
        private readonly Label _slot = new() { Name = "GridCellSettledSlot", Wrapping = TextWrapping.Wrap };
        private readonly Label _bounds = new() { Name = "GridCellSettledBounds", Wrapping = TextWrapping.Wrap };
        private readonly Label _content = new() { Name = "GridCellContentBounds", Wrapping = TextWrapping.Wrap };
        private Placement? _shown;

        internal GridCellReadout(DesignerSession session, GridCell<Control> cell, StackPanel section)
        {
            _session = session;
            _cell = cell;
            _section = section;
            Controls.Add(_slot);
            Controls.Add(_bounds);
            Controls.Add(_content);
            section.Controls.Add(this);
            Show(Read());
        }

        internal bool NeedsRefresh => _session.IsInspectorControlCurrent(_cell, this, _section) && Read() != _shown;

        internal void Refresh()
        {
            if (NeedsRefresh) { Show(Read()); }
        }

        private Placement? Read()
        {
            if (!_cell.IsVisibleInTree || _cell.Parent is not Grid grid || grid.ReadArrangedPlacement(_cell) is not { } slot)
            {
                return null;
            }
            return new(slot.Row, slot.Column, slot.RowSpan, slot.ColumnSpan, _cell.Bounds,
                _cell.Content is { IsVisibleInTree: true } child ? child.Bounds : null);
        }

        private void Show(Placement? placement)
        {
            _shown = placement;
            _bounds.Visible = _content.Visible = placement is not null;
            if (placement is not { } current)
            {
                _slot.Text = "No settled Grid slot";
                return;
            }
            _slot.Text = FormattableString.Invariant(
                $"Placed row {current.Row}, column {current.Column}. Row span {current.RowSpan}, column span {current.ColumnSpan}.");
            _bounds.Text = "Cell: " + FormatBounds(current.Bounds);
            _content.Text = current.Content is { } bounds ? "Content: " + FormatBounds(bounds) : "No visible content";
        }

        private static string FormatBounds(RectangleF bounds) =>
            FormattableString.Invariant($"X {bounds.X:0.##}, Y {bounds.Y:0.##}, {bounds.Width:0.##} × {bounds.Height:0.##}");

        private readonly record struct Placement(int Row, int Column, int RowSpan, int ColumnSpan, RectangleF Bounds, RectangleF? Content);
    }
}
