using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private void AddSharedProperties(DesignObject primary)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (DesignTable? table = primary.Table; table is not null; table = table.BaseTable)
        {
            foreach (var member in table.Members)
            {
                if (member is not IDesignValue value || IsNameMember(member) || !seen.Add(member.Name)) { continue; }
                var members = new DesignMember[_group.Length];
                int count = 0;
                foreach (var item in _group)
                {
                    if (SharedMember(item, member.Name, value.ValueType) is not { } match) { break; }
                    members[count++] = match;
                }
                if (count != _group.Length) { continue; }
                var initial = value.Read(primary.Instance);
                var editor = CreatePropertyEditor(member, value, initial, false);
                if (editor is null) { continue; }
                string category = GroupOf(table, member).ToString();
                if (!_propertySections.TryGetValue(category, out var section)) { section = CreateInspectorSection(category); }
                BindSharedProperty(_group, members, section, editor);
            }
        }
    }

    private DesignMember? SharedMember(Control item, string name, Type type)
    {
        for (DesignTable? table = _document.Find(item)?.Table; table is not null; table = table.BaseTable)
        {
            foreach (var member in table.Members)
            {
                if (member.Name == name && member is IDesignValue entry && entry.ValueType == type &&
                    _hostedMemberFilter?.Invoke(item, member) != false) { return member; }
            }
        }
        return null;
    }

    private void BindSharedProperty(Control[] group, DesignMember[] members, StackPanel section, PropertyEditor editor)
    {
        var primary = group[^1];
        var entry = (IDesignValue)members[^1];
        string name = members[^1].Name;
        editor.Control.Name = "Property" + name;
        var mode = new InspectorValueMode(name, "Default");
        bool refreshing = false;
        int request = 0;
        bool Current() => !refreshing && _group == group && IsInspectorControlCurrent(primary, editor.Control, section);
        bool Declared() => members.Select((member, i) => ((IDesignValue)member).TryReadDeclared(group[i], out _)).All(x => x);
        bool mixed = members.Where((member, i) => !Equals(((IDesignValue)member).Read(group[i]), entry.Read(primary))).Any();
        mode.Observe(Declared());
        AddInspectorPropertyRow(section, mixed ? name + " (mixed)" : name, editor.Control, mode);
        TrackPropertyDraft(editor, Submit);
        BindInspectorCompletion(editor.Control, Submit, Current, Reset);
        mode.Change = reset => reset ? Apply(true) : SubmitInspectorDraft(editor.Control, Submit);

        void Reset()
        {
            refreshing = true;
            request++;
            editor.ResetDraft(entry.Read(primary));
            editor.ErrorText = string.Empty;
            mode.Observe(Declared());
            refreshing = false;
        }

        ValueTask Submit() => Apply(false);

        async ValueTask Apply(bool reset)
        {
            if (!Current()) { return; }
            int submitted = ++request;
            var before = members.Select((member, i) => Snapshot(group[i], member, (IDesignValue)member)).ToArray();
            object? input = null;
            if (!reset)
            {
                using var draft = new DraftWatch(editor.Control, editor.DraftRevision);
                _pendingDrafts.Add(draft);
                try
                {
                    var commit = editor.CommitAsync();
                    bool pending = !commit.IsCompleted;
                    var result = await commit;
                    if (submitted != request || !Current() || pending && !draft.IsCurrent) { return; }
                    if (!result.IsSuccess) { editor.ErrorText = result.Error.Message; return; }
                    input = result.Value;
                }
                finally { EndPendingInspectorDraft(draft); }
            }
            bool accepted = ApplyTogether(() =>
            {
                foreach (var state in before)
                {
                    VerifyAuthoringOwner(state.Instance, state.Member);
                    if (!SameValueSnapshot(state, Snapshot(state.Instance, state.Member, state.Entry)))
                    {
                        throw new InvalidOperationException("A selected value changed. Apply the edit again.");
                    }
                    if (reset) { state.Entry.Reset(state.Instance); }
                    else { state.Entry.SetValue(state.Instance, input); }
                    RecordValueEdit(state);
                }
            });
            if (!accepted || !Current()) { return; }
            refreshing = true;
            editor.ErrorText = string.Empty;
            editor.Accept(entry, primary);
            mode.Observe(Declared());
            refreshing = false;
            if (mixed || reset) { RefreshAfterHistory(); }
        }
    }
}
