using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _textAreaNumbers = TextAreaMember(nameof(TextArea.ShowLineNumbers));
    private static readonly DesignMember _textAreaWrap = TextAreaMember(nameof(TextArea.WordWrap));
    private readonly Dictionary<string, Action<Control>> _textAreaValueRows = [];

    private static DesignMember TextAreaMember(string name) =>
        TextArea.DesignInfo.Members.Single(member => member.Name == name);

    private static bool IsTextAreaBoolean(DesignMember member) => member == _textAreaNumbers || member == _textAreaWrap;

    private bool TryAddTextAreaBooleanRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not TextArea area || !IsTextAreaBoolean(member)) { return false; }
        if (_catalog.UsesStockBooleanEditor)
        {
            var row = new BooleanChoiceRow(this, area, member, entry, section, "Off", "On");
            _textAreaValueRows.Add(member.Name, row.RefreshOwner);
        }
        else
        {
            AddTextAreaDraft(area, member, entry, section, member == _textAreaWrap);
        }
        return true;
    }

    private void AddTextAreaDraft<T>(TextArea area, DesignMember member, IDesignValue entry, StackPanel section,
        T defaultValue, Func<string, T?>? parse = null) where T : struct
    {
        try
        {
            var editor = parse is null ? _catalog.CreateEditor(entry.ValueType, entry.Read(area), false) : null;
            if (parse is null && editor is null)
            {
                section.Controls.Add(new Label { Text = member.Name + " (no registered editor)" });
                return;
            }
            var row = new TextAreaDraftRow<T>(this, area, member, entry, section, editor, defaultValue, parse);
            _textAreaValueRows.Add(member.Name, row.RefreshOwner);
        }
        catch (ArgumentException failure)
        {
            section.Controls.Add(new Label { Text = member.Name + ": " + failure.Message });
        }
    }

    private void OnInspectorTextAreaChanged(TextArea area, string member)
    {
        if (_textAreaValueRows.TryGetValue(member, out var refresh)) { refresh(area); }
        if (member == nameof(TextArea.VisibleLines)) { _textAreaLinesGeometry?.Refresh(); }
    }

    private static long TextAreaValueRevision(TextArea area, DesignMember member) =>
        member == _textAreaNumbers ? area.DesignLineNumbersRevision :
        member == _textAreaWrap ? area.DesignWordWrapRevision : area.DesignVisibleLinesRevision;

    private TextAreaValueBasis<T> ReadTextAreaValueBasis<T>(TextArea area, DesignMember member) where T : struct =>
        new(TextAreaValueRevision(area, member), ReadTextAreaValueState<T>(area, member));

    private TextAreaValueState<T> ReadTextAreaValueState<T>(TextArea area, DesignMember member) where T : struct =>
        new(((IDesignValue)member).TryReadDeclared(area, out var declared) ? (T?)declared : null,
            _document.Declaration(area, member)?.Value as T?);

    private bool CanPublishTextAreaValue(TextArea area, int attachment) =>
        IsActive && ReferenceEquals(_original.Host, _showing) && !_showing.IsRetiring &&
        area.Attachment == attachment && !area.IsDisposingOrDisposed && IsLiveAuthoringOwner(area);

    private bool EditTextAreaValue<T>(TextArea area, DesignMember member, int attachment, T? request,
        Func<bool> isCurrent, Action<string> showError) where T : struct
    {
        try
        {
            var before = ReadTextAreaValueState<T>(area, member);
            var after = new TextAreaValueState<T>(request, request);
            if (before != after)
            {
                PublishTextAreaValue(area, member, attachment, before, after, isCurrent);
                if (!isCurrent()) { return false; }
                RecordEdit(session => session.PublishTextAreaValue(area, member, attachment, after, before),
                    session => session.PublishTextAreaValue(area, member, attachment, before, after));
            }
            showError(string.Empty);
            return true;
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            if (isCurrent()) { showError(failure.Message); }
            return false;
        }
    }

    private void PublishTextAreaValue<T>(TextArea area, DesignMember member, int attachment, TextAreaValueState<T> expected,
        TextAreaValueState<T> desired, Func<bool>? isCurrent = null) where T : struct
    {
        long revision = TextAreaValueRevision(area, member);
        Verify(expected);
        if (!Nullable.Equals(expected.Live, desired.Live))
        {
            var entry = (IDesignValue)member;
            if (desired.Live is T declared) { entry.SetValue(area, declared); }
            else { entry.Reset(area); }
            revision++;
            Verify(expected with { Live = desired.Live });
        }
        if (!Nullable.Equals(expected.Saved, desired.Saved))
        {
            _document.Restore(area, member, desired.Saved is T declared ? new(area, member, declared) : null);
        }
        OnInspectorTextAreaChanged(area, member.Name);

        void Verify(TextAreaValueState<T> state)
        {
            if (!CanPublishTextAreaValue(area, attachment) || isCurrent?.Invoke() == false)
            {
                throw new StaleHistoryException(_retiredObjectMessage);
            }
            if (TextAreaValueRevision(area, member) != revision || ReadTextAreaValueState<T>(area, member) != state)
            {
                throw new StaleHistoryException("The TextArea setting changed outside the edit.");
            }
        }
    }

    private readonly record struct TextAreaValueState<T>(T? Live, T? Saved) where T : struct;
    private readonly record struct TextAreaValueBasis<T>(long Revision, TextAreaValueState<T> State) where T : struct;
}
