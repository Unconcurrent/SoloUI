using SoloUI;
using SoloUI.Controls;
using SoloUI.Drawing;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private readonly BrowserTable _grid = new()
    {
        CompactColumns = 1,
        Name = "Documents",
        Dock = Edges.Fill,
        Font = new("JetBrains Mono", 13)
    };
    private readonly ComboBox _mode = new() { Dock = Edges.Left, Size = new(112, 30) };
    private string[] _searchIndexes = [];
    private readonly TextBox _filter = new()
    {
        Dock = Edges.Fill,
        Placeholder = "SQL filter  Id > 100  or  Value ->> '$.Stock' < 5",
        Font = new("JetBrains Mono", 13)
    };
    private readonly Label _location = Caption("Documents");
    private readonly Label _pageInfo = Caption("");
    private readonly Stack<Place> _history = [];
    private CollectionSnapshot? _page;
    private Document? _row => _page != null && (uint)_grid.FocusedIndex < _page.Rows.Length &&
        _grid.IsSelected(_grid.FocusedIndex) ? _page.Rows[_grid.FocusedIndex] : null;
    private Place? _beforeNew;
    private bool _selecting;
    private bool _new;
    private Button _previous = null!;
    private Button _next = null!;
    private sealed record Place(Browse Query, long? Id, string Field, string Filter, bool New,
        double Top, double Left, double FieldTop, Place? BeforeNew, string Origin, string[] Path);
    private string _origin = "";

    private sealed class Cells(int count, Func<int, int, string> cell, Func<int, bool, Task>? sort = null) : TableSource
    {
        public override int Count => count;
        internal void Refresh(int row) => NotifyChanged(row, 1);
        public override string GetCell(int row, int column) => cell(row, column);
        public override ValueTask SortAsync(int column, SortDirection direction) =>
            sort == null ? default : new(sort(column, direction == SortDirection.Descending));
    }

    private SplitView BuildCollectionPage()
    {
        _grid.ToolTipText = "The database icon marks an indexed field. Click a header to sort, then click again to reverse it.";
        _filter.ToolTipText = "Filter this collection using the selected mode. Press Enter to apply.";
        _indexes.ToolTipText = "Select an index to inspect it. Double-click or press Enter for the complete definition.";
        _grid.SelectionChanged += (_, _) =>
        {
            if (!_binding && !_selecting && _page != null)
            {
                Inspect(_row, Field, false);
                SetStatus(_document.Text);
            }
            return default;
        };
        _previous = ActionButton("Previous", 86, () => MovePage(-1));
        _next = ActionButton("Next", 64, () => MovePage(1));
        var footer = Bar(_next, _previous, CopyCell(_grid), _pageInfo);
        footer.Dock = Edges.Bottom;
        _mode.SelectionChanged += (_, _) =>
        {
            _filter.Placeholder = _mode.SelectedIndex > 0 ? "Search terms" : "SQL filter  Id > 100";
            return default;
        };
        _filter.TextChanged += (_, _) => { if (!_binding) ShowLocation(); return default; };
        OnEnter(_filter, Filter);
        var main = new Panel
        {
            MinimumSize = new(360, 300),
            Controls =
            [
                Bar(ActionButton("New", 60, BeginNew), Tool("Refresh", "refresh-cw", Explain("Refresh"), Reload),
                    Tool("Back", "arrow-left", Explain("Back"), Back, Edges.Left), _location),
                Bar(_mode, ActionButton("Apply", 66, Filter), _filter), footer, _grid
            ]
        };
        return new SplitView { First = main, Second = BuildInspector(), FixedPane = FixedPane.Second, SplitterPosition = 654 };
    }

    private Task BeginNew()
    {
        if (_page != null && !_new) Inspect(null);
        return Task.CompletedTask;
    }

    private Task Filter() => _page == null ? Task.CompletedTask :
        Navigate(_page.Query with
        {
            Filter = _filter.Text.Trim(),
            Offset = 0,
            SearchIndex = _filter.Text.Trim().Length == 0 ? null : _searchIndexes.ElementAtOrDefault(_mode.SelectedIndex - 1)
        }, applying: true);

    private Task MovePage(int delta) => _page == null ? Task.CompletedTask :
        Navigate(_page.Query with { Offset = Math.Max(0, _page.Query.Offset + delta * Browse.Limit) });

    private Task Reload() => _page == null ? Task.CompletedTask : Navigate(_page.Query, _row?.Id, Field, false);
    private Place? Here => _page == null ? null : new(_page.Query, _row?.Id, Field, _filter.Text, _new,
        _grid.VerticalScrollOffset, _grid.HorizontalScrollOffset, _fields.VerticalScrollOffset, _beforeNew, _origin, _draft?.Path ?? []);

    private void ShowLocation()
    {
        if (_page == null) return;
        var query = _page.Query;
        var dirty = _filter.Text.Trim() == query.Filter ? "" : "  unapplied";
        _location.Text = $"{_origin}{query.Name}{dirty}";
    }

    private readonly Dictionary<string, Place> _places = new(StringComparer.Ordinal);

    private async Task OpenCollection(string name)
    {
        if (!_places.TryGetValue(name, out var saved))
        {
            await Navigate(new(name));
            return;
        }
        if (!await Navigate(saved.Query, saved.Id, saved.Field)) return;
        _filter.Text = saved.Filter;
        RestorePosition(saved);
    }

    private async Task Back()
    {
        if (!_history.TryPeek(out var place)) { SetStatus("No earlier document."); return; }
        if (await Navigate(place.Query, place.Id, place.Field, false))
        {
            _history.Pop();
            _origin = place.Origin;
            ShowLocation();
            _filter.Text = place.Filter;
            RestorePosition(place);
        }
    }

    private void RestorePosition(Place place)
    {
        if (place.New)
        {
            Inspect(null, place.Field);
            _beforeNew = place.BeforeNew;
        }
        ShowFields(place.Path, place.Field);
        _grid.VerticalScrollOffset = place.Top;
        _grid.HorizontalScrollOffset = place.Left;
        _fields.VerticalScrollOffset = place.FieldTop;
    }

    private void ClearPage()
    {
        _page = null;
        _draft = null;
        _keys = _searchIndexes = [];
        _mode.Items = _variant.Items = _choice.Items = [];
        _variant.Visible = false;
        _newField.Text = "";
        _parent.Enabled = _delete.Enabled = false;
        ConfigureActions("", null, false, false);
        ConfigureEditor("", false, false, Model.Unknown, null, false, null);
        SetSaveAvailable(false);
        ClosePicker();
        _beforeNew = null;
        _places.Clear();
        _new = false;
        _grid.ClearRows();
        _fields.ClearRows();
        _origin = "";
        _location.Text = "Documents";
        _indexTitle.Text = "INDEXES";
        _document.Text = "";
        _document.ToolTipText = null;
        _pageInfo.Text = _filter.Text = _edit.Text = _fieldLabel.Text = "";
        _filter.Document.ClearHistory();
        _newField.Document.ClearHistory();
        _previous.Enabled = _next.Enabled = false;
        ShowIndex(null);
        _indexNodes.Clear();
        foreach (var node in _indexes.Nodes.ToArray()) _indexes.Nodes.Remove(node);
    }

    private async Task<bool> Navigate(Browse request, long? selected = null, string field = "", bool remember = true,
        bool applying = false, bool following = false)
    {
        int revision = ++_revision;
        var prior = Here;
        if (_workspaceTabs.SelectedIndex is not (2 or 3)) SetStatus($"Reading {request.Name}…");
        try
        {
            var page = await _session.ReadCollection(request);
            if (revision != _revision) return false;
            if (prior != null && prior.Query.Name != request.Name) _places[prior.Query.Name] = prior;
            if (remember && prior != null)
                _history.Push(applying ? prior with { Filter = prior.Query.Filter } : prior);
            if (following && prior != null) _origin = $"From {prior.Query.Name} {prior.Id}  ";
            else if (prior?.Query.Name != request.Name) _origin = "";
            BindPage(page, selected, field);
            if (!remember && prior?.Query == request && prior.Id == selected)
            {
                _filter.Text = prior.Filter;
                RestorePosition(prior);
            }
            var sort = request.SearchIndex == null ? $"{request.Sort} {(request.Descending ? "descending" : "ascending")}"
                : $"{request.SearchIndex} by relevance";
            if (_workspaceTabs.SelectedIndex is 2 or 3)
                SetStatus($"Documents  {request.Name}    Ctrl+Enter to run    Ctrl+Space for autocomplete");
            else SetStatus($"{request.Name}  {sort}  " +
                (page.Contract == Model.Unknown ? "No recorded model. Values use JSON." : $"Recorded model: {page.Contract.Name}"));
            return true;
        }
        catch (Exception error) when (BrowserSession.IsUserError(error))
        {
            if (revision == _revision) SetStatus(error.Message);
            return false;
        }
    }

    private void BindPage(CollectionSnapshot page, long? selected, string field)
    {
        var request = page.Query;
        _binding = true;
        try
        {
            _page = page;
            _filter.Text = request.Filter;
            _filter.Document.ClearHistory();
            int index = _nodes.Keys.ToList().IndexOf(request.Name);
            if (index >= 0) _collections.Select(index);
            ShowLocation();
            var source = new Cells(page.Rows.Length, (r, c) => c == 0 ?
                page.Rows[r].Id.ToString(System.Globalization.CultureInfo.InvariantCulture) :
                Display(page.Rows[r], page.Fields[c], page.Contract), (c, desc) => Navigate(request with
                {
                    Offset = 0,
                    Sort = c == 0 ? "Id" : page.Fields[c],
                    StoredSort = c != 0,
                    Scalar = page.Scalar,
                    Descending = request.Sort == page.Fields[c] ? !request.Descending : desc
                }));
            _grid.Bind(source, page.Fields.Select(key => new TableColumn(key)
            {
                HeaderIcon = page.Indexed(key) ? Lucide.Get("database") : null,
                Sortable = request.SearchIndex == null && !page.Contract.Field(key).Many,
                Width = key == page.Fields[0] ? 78 : 90
            }), request.Name);
            var sorted = request.StoredSort ? Array.IndexOf(page.Fields, request.Sort, 1) : 0;
            if (request.SearchIndex == null && sorted >= 0)
                _grid.SetSortIndicator(_grid.Columns[sorted], request.Descending ? SortDirection.Descending : SortDirection.Ascending);
            _previous.Enabled = request.Offset > 0;
            _next.Enabled = page.More;
            _next.ToolTipText = page.More ? Explain("Next") : "This is the last page of the current results.";
            _previous.ToolTipText = _previous.Enabled ? Explain("Previous") : "This is the first page of the current results.";
            _pageInfo.Text = page.Rows.Length == 0 ? "No matches" :
                $"{request.Offset + 1:N0} – {request.Offset + page.Rows.Length:N0}";
            BindIndexes(page);
            int row = selected == null ? 0 : Array.FindIndex(page.Rows, r => r.Id == selected);
            Inspect(page.Rows.ElementAtOrDefault(row), field, page.Rows.Length == 0 && selected == null && request.Filter == "");
            if (_row != null) _grid.ScrollIntoView(row);
        }
        finally { _binding = false; }
    }
}
