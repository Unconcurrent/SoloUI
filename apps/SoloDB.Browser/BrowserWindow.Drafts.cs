using SoloUI;
using SoloUI.Controls;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private readonly BrowserTable _pending = new() { FillColumn = 1, Dock = Edges.Fill, Font = new("JetBrains Mono", 13) };
    private readonly TextArea _changes = Area(true);
    private (string Name, long? Id)[] _pendingKeys = [];

    private Button _resume = null!;
    private Button _commitAll = null!;
    private Button _discardPending = null!;

    private Button _merge = null!;
    private DocumentDraft? _rebased;
    private int _reviewRevision;

    private Panel BuildDrafts()
    {
        _changes.WordWrap = true;
        _merge = ActionButton("Reconcile", 118, Reconcile);
        _merge.ToolTipText = "Compare with the latest stored document and reapply your edits to it.";
        _resume = ActionButton("Edit draft", 184, ResumeDraft);
        _commitAll = ActionButton("Commit all", 110, CommitAll, style: ButtonStyle.Primary);
        _discardPending = ActionButton("Discard…", 94, RemoveDraft);
        _resume.Enabled = _commitAll.Enabled = _discardPending.Enabled = false;
        _pending.SelectionChanged += (_, _) => { ShowChanges(); return default; };
        Activate(_pending, ResumeDraft);
        return new Panel
        {
            Controls =
            [
                Bar(_commitAll, _resume, _discardPending, _merge, Caption("Pending changes")),
                new SplitView { Dock = Edges.Fill, SplitterPosition = 420, First = _pending, Second = _changes }
            ]
        };
    }

    private void ShowDrafts()
    {
        UpdatePending();
        _pendingKeys = _drafts.Keys.ToArray();
        SetStatus($"Pending  {CountLabel(_pendingKeys.Length, "document", "documents")}  " +
            CountLabel(_imports.Count, "file", "files"));
        _pending.ToolTipText = "The Count column shows changed top-level fields for documents. " +
            "Nested edits under one field count once; imports show bytes.";
        _pending.Bind(new Cells(PendingCount, (row, column) =>
        {
            if (row >= _pendingKeys.Length)
            {
                var file = _imports[row - _pendingKeys.Length];
                return column == 0 ? "Import" : column == 1 ? Path.GetFileName(file.Source) : $"{file.Length:N0} B";
            }
            var key = _pendingKeys[row];
            return column switch
            {
                0 => key.Name,
                1 => key.Id?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "New",
                _ => _drafts.TryGetValue(key, out var draft)
                    ? CountLabel(draft.ChangedFields.Length, "field", "fields")
                    : ""
            };
        }), [Column("Collection", 122), Column("Row / file", 185), Column("Count", 106)]);
        if (PendingCount > 0) _pending.Select(0);
        ShowChanges();
    }

    private void ShowChanges()
    {
        _reviewRevision++;
        _merge.Enabled = false;
        _rebased = null;
        _commitAll.Enabled = PendingCount > 0 && _drafts.Values.All(d => d.Errors.Count == 0);
        _resume.Enabled = _discardPending.Enabled = (uint)_pending.FocusedIndex < PendingCount;
        _resume.Text = SelectedImport == null ? "Edit draft" : "Open destination folder";
        _resume.ToolTipText = _resume.Enabled ? Explain(_resume.Text) : "Select a pending document or file to return to it.";
        _commitAll.ToolTipText = _commitAll.Enabled ? Explain("Commit all") : "Edit a document or stage an import first.";
        _discardPending.ToolTipText = _discardPending.Enabled ? Explain("Discard…") : "Select a pending change first.";
        if (SelectedImport is { } file)
        {
            _changes.Text = $"Import {file.Length:N0} bytes\n\nFrom   {file.Source}\nInto   {file.Destination}" +
                "\n\nCommit all stores this file and the listed document changes in one transaction.";
            return;
        }
        if ((uint)_pending.FocusedIndex >= _pendingKeys.Length)
        {
            _changes.Text = "Edits are kept here while you visit other documents or follow a reference.";
            return;
        }
        if (!_drafts.TryGetValue(_pendingKeys[_pending.FocusedIndex], out var draft)) return;
        _changes.Text = $"{CountLabel(draft.ChangedFields.Length, "top-level field", "top-level fields")} changed. " +
            "Nested edits under one field count once.\n\n" +
            string.Join("\n\n", draft.Review());
        if (draft.Original != null) _ = CompareLatest(_pendingKeys[_pending.FocusedIndex], draft, _reviewRevision);
    }

    private FileImport? SelectedImport => _imports.ElementAtOrDefault(_pending.FocusedIndex - _pendingKeys.Length);

    private async Task ResumeDraft()
    {
        if (SelectedImport is { } item)
        {
            _workspaceTabs.SelectedIndex = 1;
            await NavigateFileSystemAsync(ParentPath(item.Destination), true, item.Destination);
            return;
        }
        if ((uint)_pending.FocusedIndex >= _pendingKeys.Length) return;
        var key = _pendingKeys[_pending.FocusedIndex];
        var draft = _drafts[key];
        var location = draft.Resume;
        string field = location.Field;
        var current = _page?.Query.Name == key.Name ? _page.Rows.FirstOrDefault(row => row.Id == key.Id) : null;
        if (current != null) Inspect(current, field);
        else
        {
            if (!await Navigate(new(key.Name, key.Id == null ? "" : $"Id = {key.Id}"), key.Id, field)) return;
            if (key.Id == null) Inspect(null, field);
            else if (_row == null)
            {
                SetStatus("The document has been deleted. The draft remains here for copying or discarding.");
                return;
            }
        }
        _workspaceTabs.SelectedIndex = 0;
        ShowFields(location.Path, field);
        if (location.Raw) LoadField(true);
        if (draft.Errors.TryGetValue(draft.Address(field), out var invalid)) SetStatus($"{field}: {invalid.Reason}");
        if (_fields.FocusedIndex >= 0) _fields.ScrollIntoView(_fields.FocusedIndex);
        if (_activeEditor.Visible && !_activeEditor.ReadOnly) _activeEditor.Focus();
        else _fields.Focus();
    }

    private Task RemoveDraft()
    {
        if (SelectedImport is { } item)
        {
            return Confirm($"Discard the staged import to {item.Destination}?", () =>
            {
                _imports.Remove(item);
                ShowDrafts();
                return Task.CompletedTask;
            });
        }
        if ((uint)_pending.FocusedIndex >= _pendingKeys.Length) return Task.CompletedTask;
        var key = _pendingKeys[_pending.FocusedIndex];
        return Confirm($"Discard draft for {key.Name} {key.Id}?", () =>
        {
            _drafts.Remove(key);
            if (_page != null && key == CurrentKey) _ = Discard();
            if (_grid.Items is Cells grid && _page?.Query.Name == key.Name)
            {
                int index = Array.FindIndex(_page.Rows, row => row.Id == key.Id);
                if (index >= 0) grid.Refresh(index);
            }
            ShowDrafts();
            return Task.CompletedTask;
        });
    }
}
