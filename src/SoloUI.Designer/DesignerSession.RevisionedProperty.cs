using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private void AddRevisionedProperty(Control owner, DesignMember member, IDesignValue entry, StackPanel section,
        Func<object, long> revision)
    {
        var property = new RevisionedProperty(owner, member, entry, owner.Attachment, revision);
        var basis = property.Read(this);
        PropertyEditor? editor;
        try { editor = CreatePropertyEditor(member, entry, entry.Read(owner), multiline: false); }
        catch (ArgumentException failure)
        {
            section.Controls.Add(new Label { Text = member.Name + ": " + failure.Message });
            return;
        }
        if (editor is null)
        {
            section.Controls.Add(new Label { Text = member.Name + " (no registered editor)" });
            return;
        }

        var input = editor.Control;
        input.Name = "Property" + member.Name;
        var mode = new InspectorValueMode(member.Name, "Default");
        mode.Observe(basis.State.HasLiveDeclaration);
        AddInspectorPropertyRow(section, member.Name, input, mode);
        if (editor.LiveText && owner is LinkLabel link && ReferenceEquals(member, LinkLabel.CaptionMember) && input is TextField field)
        {
            _linkCaptionRow = new(this, link, property, field, section, mode);
            return;
        }

        int request = 0;
        TrackPropertyDraft(editor, Apply);
        mode.Change = useDefault =>
        {
            if (!useDefault) { return SubmitInspectorDraft(input, Apply); }
            request++;
            if (Admit(basis) && Commit(value: null, reset: true)) { editor.ResetDraft(entry.Read(owner)); }
            return default;
        };
        BindInspectorCompletion(input, Apply, Current, () =>
        {
            request++;
            basis = property.Read(this);
            editor.ResetDraft(entry.Read(owner));
            mode.Observe(basis.State.HasLiveDeclaration);
        });

        bool Current() => IsInspectorControlCurrent(owner, input, section);
        void Error(string message) => editor.ErrorText = message;
        bool Admit(RevisionedBasis expected)
        {
            if (!CanEdit(owner, input, section, Error, member)) { return false; }
            if (owner.Attachment != property.Attachment)
            {
                Error(_retiredObjectMessage);
                return false;
            }
            var current = property.Read(this);
            if (current == expected) { return true; }
            basis = current;
            mode.Observe(basis.State.HasLiveDeclaration);
            Error("The live or saved value changed. Review the draft and press Enter again.");
            return false;
        }

        ValueTask Apply()
        {
            var acceptedBasis = basis;
            if (!Admit(acceptedBasis)) { return default; }
            int submitted = ++request;
            return ApplyGuardedDraftAsync(editor,
                () => submitted == request && Admit(acceptedBasis),
                value => Commit(value, reset: false), () => editor.Accept(entry, owner));
        }

        bool Commit(object? value, bool reset)
        {
            if (!Current()) { return false; }
            try
            {
                var before = basis.State;
                var desired = before with
                {
                    HasLiveDeclaration = !reset,
                    LiveValue = value,
                    Declaration = reset ? null : new(owner, member, value),
                };
                property.Publish(this, before, desired, basis.Revision, Current);
                basis = property.Read(this);
                mode.Observe(basis.State.HasLiveDeclaration);
                var after = basis.State;
                RecordRevisionedEdit(property, before, after);
                Error(string.Empty);
                return true;
            }
            catch (Exception failure) when (failure is ArgumentException or InvalidOperationException)
            {
                if (Current()) { Error(failure.Message); }
                return false;
            }
        }
    }

    private void RecordRevisionedEdit(RevisionedProperty property, ValueSnapshot before, ValueSnapshot after,
        Control? liveEditor = null)
    {
        if (SameMemberSnapshot(before, after, Equals)) { return; }

        int epoch = _companion.OwnSurface.FocusEpoch;
        before = CoalesceLiveEdit(before, liveEditor, epoch);
        if (SameMemberSnapshot(before, after, Equals))
        {
            _textEdit = null;
            UpdateHistoryButtons();
            ScheduleOutput();
            return;
        }

        RecordEdit(session => property.Replay(session, after, before), session => property.Replay(session, before, after));
        _textEdit = liveEditor is { IsFocused: true } ? new(liveEditor, epoch, before, after) : null;
    }

    private readonly record struct RevisionedBasis(ValueSnapshot State, long Revision);

    private sealed class RevisionedProperty(Control owner, DesignMember member, IDesignValue entry,
        int attachment, Func<object, long> readRevision)
    {
        internal int Attachment { get; } = attachment;

        internal RevisionedBasis Read(DesignerSession session) =>
            new(session.Snapshot(owner, member, entry), readRevision(owner));

        internal void Replay(DesignerSession session, ValueSnapshot expected, ValueSnapshot desired) =>
            Publish(session, expected, desired, readRevision(owner));

        internal void Publish(DesignerSession session, ValueSnapshot expected, ValueSnapshot desired, long revision,
            Func<bool>? rowCurrent = null)
        {
            Verify(expected);
            if (!SameDeclaration(expected, desired))
            {
                revision = unchecked(revision + 1);
                if (desired.HasLiveDeclaration) { entry.SetValue(owner, desired.LiveValue); }
                else { entry.Reset(owner); }
                Verify(desired with { Declaration = expected.Declaration });
            }
            if (expected.Declaration != desired.Declaration)
            {
                session._document.Restore(owner, member, desired.Declaration);
            }

            void Verify(ValueSnapshot state)
            {
                session.VerifyHistoryOwner(owner, member);
                if (owner.Attachment != Attachment || rowCurrent?.Invoke() == false)
                {
                    throw new StaleHistoryException(_retiredObjectMessage);
                }
                var live = Read(session);
                if (live.Revision != revision || !SameMemberSnapshot(live.State, state, Equals))
                {
                    throw new StaleHistoryException("The live or saved value changed outside the edit.");
                }
            }
        }

        private static bool SameDeclaration(ValueSnapshot a, ValueSnapshot b) =>
            a.HasLiveDeclaration == b.HasLiveDeclaration && (!a.HasLiveDeclaration || Equals(a.LiveValue, b.LiveValue));
    }
}
