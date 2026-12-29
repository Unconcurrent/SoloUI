using SoloUI;
using SoloUI.Controls;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private async Task CommitDocument()
    {
        if (_page == null || (!_new && _row == null) || !_drafts.TryGetValue(CurrentKey, out var draft)) return;
        if (_saving || _opening || _running) return;
        var origin = Here!;
        var key = CurrentKey;
        _saving = _stopCallback.Visible = true;
        _workspaceTabs.Enabled = _collections.Enabled = false;
        try
        {
            var id = (await _session.Commit([draft.Edit()], []))[0];
            _drafts.Remove(key);
            var destination = origin.New ? new Browse(key.Item1, $"Id = {id}") : origin.Query;
            if (origin.BeforeNew != null) _history.Push(origin.BeforeNew);
            if (await Navigate(destination, id, origin.Field, false))
                SetStatus(_row?.Id == id ? $"Committed {key.Item1}  Id {id}  fields {draft.ChangedFields.Length}" :
                    $"Committed {key.Item1}  Id {id}. It is outside the current results.");
            else SetStatus($"Committed {key.Item1}  Id {id}. Refresh failed. " + _status.Text);
        }
        catch (DocumentConflict conflict) { ReviewConflict(conflict); }
        finally
        {
            _saving = _stopCallback.Visible = false;
            _workspaceTabs.Enabled = _collections.Enabled = true;
        }
    }

    private Task Discard()
    {
        if (_page != null && (_new || _row != null))
        {
            _drafts.Remove(CurrentKey);
            if (_new && _beforeNew is { } place)
            {
                Inspect(_page.Rows.FirstOrDefault(row => row.Id == place.Id), place.Field, false);
                RestorePosition(place);
            }
            else Inspect(_row, Field, false);
            if (_row != null && _grid.Items is Cells rows) rows.Refresh(_grid.FocusedIndex);
            SetStatus($"Discarded draft. {_document.Text}");
        }
        return Task.CompletedTask;
    }

    private async Task Confirm(string message, Func<Task> accept)
    {
        var answer = await MessageDialog.ShowAsync(this, message, new MessageDialogOptions { Buttons = MessageDialogButtons.YesNo });
        if (answer.IsSuccess && answer.Value == DialogResult.Yes) await accept();
    }

    private async Task DeleteRow()
    {
        if (_page == null || _row == null || _running || _saving) return;
        var row = _row;
        int position = _grid.FocusedIndex;
        long? next = _page.Rows.ElementAtOrDefault(position + 1)?.Id ?? _page.Rows.ElementAtOrDefault(position - 1)?.Id;
        var query = _page.Query;
        var review = await _session.PreviewDelete(query.Name, row.Id);
        if (_row != row || _page?.Query != query || !await ApproveDeletion(review)) return;

        _stopCallback.Visible = true;
        _saving = true;
        try { await _session.Delete(query.Name, row, review); }
        finally { _stopCallback.Visible = _saving = false; }
        foreach (var item in review.Entries.Where(item => item.Delete))
            _drafts.Remove((item.Row.Name, item.Row.Id));
        UpdatePending();
        await Navigate(query, next, Field, false);
        SetStatus(review.Outcome);
    }

    private async Task<bool> ApproveDeletion(DeletionReview review)
    {
        using var dialog = new Dialog { Title = "SoloDB Browser — Review deletion", Size = new(670, 380), MinimumSize = new(480, 260) };
        var details = Area(true);
        details.WordWrap = true;
        details.Text = string.Join("\n\n", review.Entries.Select(item =>
        {
            bool draft = item.Delete && _drafts.ContainsKey((item.Row.Name, item.Row.Id));
            return item.Title + "\n" + item.Effect + (draft ? "\nThe pending draft will also be discarded." : "");
        }));
        var cancel = new Button { Text = review.Blocked ? "Close" : "Cancel", Dock = Edges.Right, Size = new(100, 30) };
        cancel.Click += (_, _) => { dialog.DialogResult = DialogResult.Cancel; return default; };
        dialog.DefaultButton = dialog.CancelButton = cancel;
        var delete = new Button { Text = "Delete", Dock = Edges.Right, Size = new(100, 30), Visible = !review.Blocked, Margin = new(6, 0) };
        delete.Click += (_, _) => { dialog.DialogResult = DialogResult.Yes; return default; };
        string heading = review.Blocked ? "Cannot delete while restricted links exist" :
            review.Count == 1 ? "Delete 1 document?" : $"Delete {review.Count} documents?";
        var footer = Bar(cancel, delete);
        footer.Dock = Edges.Bottom;
        dialog.Controls.Add(new Panel { Dock = Edges.Fill, Padding = new(12), Controls = [Heading(heading), footer, details] });
        var answer = await dialog.ShowDialogAsync(this);
        return !review.Blocked && answer.IsSuccess && answer.Value == DialogResult.Yes;
    }
}
