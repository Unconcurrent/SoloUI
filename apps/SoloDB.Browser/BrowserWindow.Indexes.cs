using SoloUI;
using SoloUI.Controls;
using SoloUI.Drawing;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private readonly Label _indexTitle = Heading("INDEXES");
    private readonly TreeView _indexes = new() { Dock = Edges.Fill };
    private readonly Dictionary<TreeNode, IndexInfo> _indexNodes = [];
    private Button _dropIndex = null!;
    private Button _definition = null!;
    private Panel _searchTools = null!;
    private readonly TextBox _indexCollection = IndexValue();
    private readonly TextBox _indexField = IndexValue();
    private readonly TextBox _indexKind = IndexValue();
    private readonly TextBox _indexType = IndexValue();

    private Panel BuildIndexes()
    {
        _indexes.SelectionChanged += (_, _) => { ShowIndex(SelectedIndexInfo()); return default; };
        Activate(_indexes, ViewDefinition);
        _dropIndex = ActionButton("Drop…", 72, DropIndex);
        _definition = ActionButton("Definition…", 110, ViewDefinition, Edges.Left);
        _searchTools = Bar(
            Tool("Rebuild", "refresh-cw", "Rebuild this full-text search index.", () => SearchAction(IndexAction.Rebuild)),
            Tool("Verify", "list-checks", "Check this search index for errors.", () => SearchAction(IndexAction.Verify)),
            Tool("Optimize", "zap", "Optimize this full-text search index.", () => SearchAction(IndexAction.Optimize)));
        _searchTools.Dock = Edges.Bottom;
        var actions = Bar(_dropIndex, _definition);
        actions.Dock = Edges.Bottom;
        var metadata = new Panel
        {
            Dock = Edges.Bottom,
            Size = new(0, 120),
            Controls =
            [
                IndexValueRow("Type", _indexType),
                IndexValueRow("Kind", _indexKind),
                IndexValueRow("Field", _indexField),
                IndexValueRow("Collection", _indexCollection)
            ]
        };
        ShowIndex(null);
        return new Panel { Padding = new(8), Controls = [_indexTitle, actions, _searchTools, metadata, _indexes] };
    }

    private void ShowIndex(IndexInfo? index)
    {
        bool mutable = index is { Primary: false };
        _dropIndex.Enabled = _definition.Enabled = mutable;
        _searchTools.Visible = index?.Search == true;
        _dropIndex.ToolTipText = index == null ? "Select an index to remove it." :
            index.Primary ? "The collection primary key cannot be removed." : Explain("Drop…");
        _definition.ToolTipText = index == null ? "Select an index to view its definition." : index.Primary ?
            "The collection primary key is defined by SoloDB." :
            $"Read or copy the full definition of {index.Name}.";
        _indexCollection.Text = _page?.Query.Name ?? "";
        _indexField.Text = IndexField(index);
        _indexKind.Text = IndexKind(index);
        _indexType.Text = IndexType(index);
    }

    private string IndexField(IndexInfo? index) => index?.Primary == true && _page != null
        ? _page.Fields[0] : index?.Fields ?? (_page == null ? "" : _page.Fields[0]);

    private string IndexKind(IndexInfo? index) => index?.Primary == true ? "Primary key" :
        index?.Kind ?? (_page == null ? "" : "Primary key");

    private Task ViewDefinition() => SelectedIndexInfo() is { } index
        && !index.Primary
        ? ShowIndexText("Index definition", index.Definition,
            ("Collection", _page?.Query.Name ?? ""), ("Field", index.Fields), ("Kind", index.Kind), ("Type", IndexType(index)))
        : Task.CompletedTask;

    private string IndexType(IndexInfo? index)
    {
        if (_page is null) return index is null ? "" : index.Search ? "Text" : "Expression";
        if (index?.Primary != false) return "Int64";
        if (index.SortKey is { } key) return _page.Contract.Field(key).Label;
        return index.Search ? "Text" : "Expression";
    }

    private static TextBox IndexValue() => new()
    {
        Dock = Edges.Fill,
        ReadOnly = true,
        Font = new("JetBrains Mono", 12)
    };

    private static Panel IndexValueRow(string name, TextBox value) => new()
    {
        Dock = Edges.Top,
        Size = new(0, 28),
        Controls = [new Label { Text = name, Dock = Edges.Left, Size = new(88, 28), VerticalTextAlignment = Alignment.Center }, value]
    };

    private async Task ShowIndexText(string title, string text, params (string Name, string Value)[] details)
    {
        using var dialog = new Dialog
        {
            Title = $"SoloDB Browser — {title}",
            Size = new(Math.Min(Size.Width - 56, 1120), 320),
            MinimumSize = new(440, 235)
        };
        var content = Area(true);
        content.Text = text;
        content.Font = new("JetBrains Mono", 13);
        var metadata = new Panel
        {
            Dock = Edges.Top,
            Size = new(0, details.Length * 28),
            Controls = [.. details.Reverse().Select(detail => IndexValueRow(detail.Name, DefinitionValue(detail.Value)))]
        };
        var close = new Button { Text = "Close", Size = new(92, 30), Dock = Edges.Right };
        close.Click += (_, _) => { dialog.DialogResult = DialogResult.Cancel; return default; };
        dialog.CancelButton = close;
        var copy = new Button { Text = "Copy all", Size = new(96, 30), Dock = Edges.Left };
        copy.ToolTipText = "Copy the complete text, including everything outside the visible area.";
        var feedback = Caption("");
        copy.Click += (_, _) =>
        {
            var result = Application.Current!.Clipboard.SetText(text);
            feedback.Text = result.IsSuccess ? "  Copied" : result.Error.Message;
            return default;
        };
        var footer = Bar(close, copy, feedback);
        footer.Dock = Edges.Bottom;
        dialog.Controls.Add(new Panel { Dock = Edges.Fill, Padding = new(12), Controls = [metadata, footer, content] });
        await dialog.ShowDialogAsync(this);
    }

    private static TextBox DefinitionValue(string value)
    {
        var editor = IndexValue();
        editor.Text = value;
        editor.ToolTipText = "Select this value and press Ctrl+C to copy it.";
        return editor;
    }

    private IndexInfo? SelectedIndexInfo() =>
        _indexes.FocusedNode is { } node ? _indexNodes.GetValueOrDefault(node) : null;

    private void BindIndexes(CollectionSnapshot page)
    {
        var selected = SelectedIndexInfo();
        _searchIndexes = page.Indexes.Where(i => i.Search).Select(i => i.Name).ToArray();
        _mode.Visible = _searchIndexes.Length > 0;
        _mode.Items = ["SQL filter", .. _searchIndexes];
        _mode.SelectedIndex = Array.IndexOf(_searchIndexes, page.Query.SearchIndex) + 1;
        _indexTitle.Text = $"{page.Query.Name} indexes";
        _indexNodes.Clear();
        foreach (var node in _indexes.Nodes.ToArray()) _indexes.Nodes.Remove(node);
        var primary = new IndexInfo("Primary key", "", false, true, null, page.Fields[0], Primary: true);
        var all = new[] { primary }.Concat(page.Indexes).ToArray();
        foreach (var index in all)
        {
            var node = new TreeNode(index.Primary ? "Primary key" : index.SortKey ?? index.Name)
            {
                Icon = Lucide.Get(index.Search ? "search" : "database"),
                Detail = index.Primary ? "Int64" : index.Search ? "Search" : index.Unique ? "Unique" : "Index"
            };
            _indexNodes.Add(node, index);
            _indexes.Nodes.Add(node);
        }
        int position = selected is { Primary: false } current ? Array.FindIndex(page.Indexes,
            index => index.Name == current.Name && index.Search == current.Search) + 1 : 0;
        if (position == 0 && page.Query.SearchIndex is { } search)
            position = Array.FindIndex(page.Indexes, index => index.Search && index.Name == search) + 1;
        _indexes.Select(Math.Max(0, position));
        ShowIndex(SelectedIndexInfo());
    }

    private async Task ChangeIndex(string field, IndexAction action)
    {
        if (_page == null || field == "" || _opening) return;
        if ((_page.Scalar || field == _page.Fields[0]) && action is IndexAction.Create or IndexAction.Unique)
            throw new InvalidOperationException("Select a document field to index.");
        var page = _page;
        var message = await _session.ChangeIndex(page.Query.Name, field, action);
        if (page != _page) return;
        if (action == IndexAction.Verify) await ShowIndexText("Index verification", message,
            ("Collection", page.Query.Name), ("Field", field), ("Kind", "Verification"), ("Type", ""));
        else if (action is IndexAction.Rebuild or IndexAction.Optimize) { SetStatus(message); return; }
        else if (action == IndexAction.DropSearch && field == page.Query.SearchIndex)
            await Navigate(new(page.Query.Name), remember: false);
        else await Reload();
        SetStatus(message);
    }

    private Task DropIndex()
    {
        if (SelectedIndexInfo() is not { Primary: false } index) return Task.CompletedTask;
        var action = index.Search ? IndexAction.DropSearch : IndexAction.Drop;
        return Confirm($"Drop {index.Name}?", () => ChangeIndex(index.Name, action));
    }

    private Task SearchAction(IndexAction action) => SelectedIndexInfo() is { Search: true } index
        ? ChangeIndex(index.Name, action) : Task.CompletedTask;
}
