using System.Text.Json.Nodes;
using SoloUI;
using SoloUI.Controls;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private readonly BrowserTable _targets = new()
    {
        FillColumn = 0,
        Dock = Edges.Fill,
        Font = new("JetBrains Mono", 12),
        Name = "Targets"
    };
    private readonly TextBox _findTarget = new() { Dock = Edges.Fill, Placeholder = "Name, key or path" };
    private readonly TextArea _targetPreview = Area(true);
    private readonly Label _targetTitle = Caption("");
    private Panel _picker = null!;
    private LinkEdit? _picking;
    private Button _assign = null!, _nextTargets = null!, _previousTargets = null!, _showLinked = null!;
    private Target[] _choices = [];
    private int _targetOffset, _requestTargets;
    private bool _onlyLinked;
    private Target? SelectedTarget => _choices.ElementAtOrDefault(_targets.FocusedIndex);

    private Panel BuildPicker()
    {
        _targets.SelectionChanged += (_, _) => { PreviewTarget(); return default; };
        _targetPreview.Dock = Edges.Bottom;
        _targetPreview.Size = new(0, 140);
        _targetPreview.WordWrap = true;
        _assign = ActionButton("Link", 84, AssignTarget, style: ButtonStyle.Primary);
        _showLinked = ActionButton("Linked", 80, () => FindTargets(0, !_onlyLinked));
        _nextTargets = Tool("Next targets", "chevron-right", "Show the next matching targets.", () => FindTargets(_targetOffset + 100));
        _previousTargets = Tool("Previous targets", "chevron-left", "Show the previous matches.", () => FindTargets(_targetOffset - 100));
        OnEnter(_findTarget, () => FindTargets(0));
        Activate(_targets, AssignTarget);
        var clear = ActionButton("Clear links", 104, () => ApplyLinks([]), Edges.Left);
        clear.ToolTipText = "Remove all links in this field from the draft. The targets remain stored.";
        var open = ActionButton("Inspect", 83, InspectTarget);
        open.ToolTipText = "Follow this target without changing the source document.";
        _picker = new Panel
        {
            Dock = Edges.Fill,
            Visible = false,
            Controls =
            [
                Bar(ActionButton("Done", 64, () => { ClosePicker(); return Task.CompletedTask; }), _targetTitle),
                Bar(Tool("Find", "search", "Find matching targets. Enter also searches.", () => FindTargets(0)), _showLinked, _findTarget),
                Bottom(clear, _assign, open),
                _targetPreview, Bottom(_nextTargets, _previousTargets, Caption("Matching targets")), _targets
            ]
        };
        return _picker;
    }

    private void ClosePicker()
    {
        _requestTargets++;
        _picking = null;
        _picker.Visible = false;
        _body.Visible = true;
    }

    private async Task<LinkEdit?> ReadLinks(DocumentDraft draft, string field, Relation relation)
    {
        if (draft.Links.TryGetValue(field, out var pending)) return pending;
        var result = await _session.Links(_page!.Query.Name, draft.Original?.Id, field, relation);
        return draft == _draft && field == Field ? result : null;
    }

    private async Task DescribeLinks(DocumentDraft draft, string field, Relation relation)
    {
        try
        {
            if (await ReadLinks(draft, field, relation) is not { } links || draft != _draft || Field != field) return;
            _loadingField = true;
            _edit.Text = links.Current.Length == 0 ? $"No linked {relation.Target}. Choose a target." :
                string.Join("\n", links.Current.Select(item => item.Title));
            _follow.Enabled = links.Current.Length != 0;
        }
        catch (Exception error) when (BrowserSession.IsUserError(error)) { SetStatus(error.Message); }
        finally { _loadingField = false; }
    }

    private async Task ChooseTarget()
    {
        if (_draft == null || CurrentRelation is not { } relation) return;
        if (await ReadLinks(_draft, Field, relation) is not { } links) return;
        _picking = links;
        _findTarget.Text = "";
        _body.Visible = false;
        _picker.Visible = true;
        await FindTargets(0);
        _findTarget.Focus();
    }

    private async Task FindTargets(int offset, bool linked = false)
    {
        if (_picking is not { } links) return;
        int rev = ++_requestTargets;
        var entries = linked ? links.Current.Skip(offset).Take(101).ToArray() :
            await _session.Targets(links.Relation, _findTarget.Text, offset);
        if (rev != _requestTargets) return;
        _onlyLinked = linked;
        _showLinked.Text = linked ? "All" : "Linked";
        _showLinked.ToolTipText = linked ? "Browse every target." : "Show only the links in this draft, including missing targets.";
        _targetOffset = offset;
        _choices = entries.Take(100).ToArray();
        _targetTitle.Text = $"{Field} ({links.Current.Length} linked)";
        _nextTargets.Enabled = entries.Length > 100;
        _previousTargets.Enabled = offset > 0;
        var ids = links.Current.Select(t => t.Id).ToHashSet();
        _targets.Bind(new Cells(_choices.Length, (r, c) => c switch
        {
            0 => _choices[r].Title,
            1 => ids.Contains(_choices[r].Id) ? "Linked" : "",
            _ => _choices[r].Id.ToString(System.Globalization.CultureInfo.InvariantCulture)
        }), [Column(links.Relation.Target, 212), Column("State", 76), Column("Row", 70)]);
        if (_choices.Length != 0) _targets.Select(0);
        PreviewTarget();
    }

    private void PreviewTarget()
    {
        var target = SelectedTarget;
        _targetPreview.Text = target?.Detail ?? "No matches.";
        _assign.Enabled = target != null;
        _assign.Text = _picking?.Current.Any(item => item.Id == target?.Id) == true ? "Unlink" :
            _picking is { Relation.Many: false, Current.Length: > 0 } ? "Replace" : "Link";
        _assign.ToolTipText = $"{_assign.Text} the selected target in this draft.";
    }

    private Task AssignTarget()
    {
        if (_picking is not { } links || SelectedTarget is not { } item) return Task.CompletedTask;
        return ApplyLinks(links.Current.Any(t => t.Id == item.Id) ? links.Current.Where(t => t.Id != item.Id).ToArray() :
            links.Relation.Many ? [.. links.Current, item] : [item]);
    }

    private async Task ApplyLinks(Target[] chosen)
    {
        if (_draft == null || _picking is not { } links) return;
        _picking = links with { Current = chosen };
        if (!links.Relation.Many) _draft.Set(Field, chosen.Length == 0 ? null : JsonValue.Create(chosen[0].Id));
        if (links.Original.Select(t => t.Id).Order().SequenceEqual(chosen.Select(t => t.Id).Order())) _draft.Links.Remove(Field);
        else _draft.Links[Field] = _picking;
        UpdateDraft();
        LoadField();
        if (!links.Relation.Many) ClosePicker();
        else
        {
            int index = _targets.FocusedIndex;
            await FindTargets(_targetOffset, _onlyLinked);
            if ((uint)index < _choices.Length) _targets.Select(index);
        }
    }

    private async Task InspectTarget()
    {
        if (_picking == null || SelectedTarget is not { } target) return;
        var relation = _picking.Relation;
        ClosePicker();
        await FollowTarget(relation, target);
    }

    private async Task Follow()
    {
        if (_draft == null || CurrentRelation is not { } relation) return;
        if (await ReadLinks(_draft, Field, relation) is not { } links) return;
        if (links.Current.Length == 1 && !links.Current[0].Missing) await FollowTarget(relation, links.Current[0]);
        else
        {
            await ChooseTarget();
            if (links.Current.Length > 0) await FindTargets(0, true);
        }
    }

    private async Task FollowTarget(Relation relation, Target target)
    {
        if (target.Missing) throw new InvalidOperationException("The linked target is missing. Choose a replacement or unlink it.");
        if (relation.FileColumn == null)
        {
            await Navigate(new(relation.Target, $"Id = {target.Id}"), target.Id, following: true);
            return;
        }
        _fileHistory.Push(new(_fileCurrentPath, _selectedFileSystemPath, _linkedFiles, Here, _sourceLink));
        ShowFileSource(new($"{_document.Text}  {Field}", target.Title));
        _workspaceTabs.SelectedIndex = 1;
        await NavigateFileSystemAsync(target.Title, false);
    }
}
