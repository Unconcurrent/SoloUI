using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _toggleIsOn = Toggle.DesignInfo.Members.Single(member => member.Name == nameof(Toggle.IsOn));
    private static readonly DesignMember _toggleChecked =
        ToggleButton.DesignInfo.Members.Single(member => member.Name == nameof(ToggleButton.Checked));
    private Action<Control>? _toggleStateRow;

    private static bool IsToggleState(DesignMember member) => member == _toggleIsOn || member == _toggleChecked;

    private bool TryAddToggleStateRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not Control control || !IsToggleState(member) ||
            (member == _toggleIsOn ? control is not Toggle : control is not ToggleButton)) { return false; }
        var labels = member == _toggleIsOn ? (Off: "Off", On: "On") : (Off: "Unchecked", On: "Checked");
        if (_catalog.UsesStockBooleanEditor)
        {
            var choice = new BooleanChoiceRow(this, control, member, entry, section, labels.Off, labels.On);
            _toggleStateRow = choice.RefreshOwner;
        }
        else
        {
            try
            {
                AddRegisteredToggleState(control, member, entry, section, labels);
            }
            catch (ArgumentException failure)
            {
                section.Controls.Add(new Label { Text = member.Name + ": " + failure.Message });
            }
        }
        return true;
    }

    private void OnInspectorToggleStateChanged(Control control) => _toggleStateRow?.Invoke(control);

    private void AddRegisteredToggleState(Control owner, DesignMember member, IDesignValue entry, StackPanel section,
        (string Off, string On) labels)
    {
        var editor = _catalog.CreateEditor(entry.ValueType, entry.Read(owner), false);
        if (editor is null)
        {
            section.Controls.Add(new Label { Text = member.Name + " (no registered editor)" });
            return;
        }

        var input = editor.Control;
        input.Name = "Property" + member.Name;
        var state = new Label { Name = member.Name + "ToggleState", Wrapping = TextWrapping.Wrap };
        section.Controls.Add(new Label { Text = member.Name });
        section.Controls.Add(state);
        section.Controls.Add(input);

        int attachment = owner.Attachment;
        int request = 0;
        var basis = ReadToggleStateBasis(owner, member);
        var mode = new InspectorValueMode(member.Name, "Default");
        mode.Change = useDefault =>
        {
            if (!useDefault) { return Apply(); }
            request++;
            if (CanEditRow() && Commit(null)) { Accept(); }
            return default;
        };
        BindInspectorCompletion(input, Apply, IsCurrent, () => { request++; Accept(); });
        TrackPropertyDraft(editor, Apply);
        section.Controls.Add(mode);
        _toggleStateRow = Refresh;
        Refresh(owner);

        bool IsCurrent() => IsInspectorControlCurrent(owner, input, section);

        bool CanEditRow()
        {
            if (!CanEdit(owner, input, section, ShowError)) { return false; }
            if (IsLiveToggleOwner(owner, attachment)) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        ValueTask Apply()
        {
            int submitted = ++request;
            return ApplyGuardedDraftAsync(editor, () => submitted == request && CanEditRow() && Admit(),
                value => value is bool flag && Commit(flag), Accept);
        }

        bool Admit()
        {
            var current = ReadToggleStateBasis(owner, member);
            if (current == basis) { return true; }
            basis = current;
            ShowError("The live or saved toggle state changed. Review the value and press Enter again.");
            return false;
        }

        bool Commit(bool? value) => EditToggleState(owner, member, attachment, value, IsCurrent, ShowError);

        void Accept()
        {
            basis = ReadToggleStateBasis(owner, member);
            editor.Accept(entry, owner);
            Refresh(owner);
        }

        void ShowError(string message) => editor.ErrorText = message;

        void Refresh(Control control)
        {
            if (!ReferenceEquals(control, owner) || !IsCurrent()) { return; }
            var current = ReadToggleState(owner, member);
            mode.Observe(current.Live.HasValue);
            state.Text = $"Live: {Describe(current.Live)} · Saved: {Describe(current.Saved)}";
        }

        string Describe(bool? value) => value switch
        {
            true => "Explicit: " + labels.On,
            false => "Explicit: " + labels.Off,
            null => "Default: " + labels.Off,
        };
    }

    private static long ToggleStateRevision(Control owner) => owner is Toggle toggle
        ? toggle.DesignStateRevision : ((ToggleButton)owner).DesignStateRevision;

    private ToggleStateBasis ReadToggleStateBasis(Control owner, DesignMember member) =>
        new(ToggleStateRevision(owner), ReadToggleState(owner, member));

    private ToggleState ReadToggleState(Control owner, DesignMember member) =>
        new(((IDesignValue)member).TryReadDeclared(owner, out var value) ? (bool?)value : null,
            _document.Declaration(owner, member)?.Value as bool?);

    private bool IsLiveToggleOwner(Control owner, int attachment) =>
        IsActive && ReferenceEquals(_original.Host, _showing) && !_showing.IsRetiring &&
        owner.Attachment == attachment && !owner.IsDisposingOrDisposed && IsLiveAuthoringOwner(owner);

    private bool EditToggleState(Control owner, DesignMember member, int attachment, bool? value,
        Func<bool> isCurrent, Action<string> showError)
    {
        try
        {
            var before = ReadToggleState(owner, member);
            var after = new ToggleState(value, value);
            if (before != after)
            {
                PublishToggleState(owner, member, attachment, before, after, isCurrent);
                if (!isCurrent()) { return false; }
                RecordEdit(session => session.PublishToggleState(owner, member, attachment, after, before),
                    session => session.PublishToggleState(owner, member, attachment, before, after));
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

    private void PublishToggleState(Control owner, DesignMember member, int attachment, ToggleState expected,
        ToggleState desired, Func<bool>? isCurrent = null)
    {
        long revision = ToggleStateRevision(owner);
        Verify(expected);
        if (expected.Live != desired.Live)
        {
            var entry = (IDesignValue)member;
            if (desired.Live is bool value) { entry.SetValue(owner, value); }
            else { entry.Reset(owner); }
            revision++;
            Verify(expected with { Live = desired.Live });
        }

        if (expected.Saved != desired.Saved)
        {
            _document.Restore(owner, member, desired.Saved is bool value ? new(owner, member, value) : null);
        }
        OnInspectorToggleStateChanged(owner);

        void Verify(ToggleState state)
        {
            if (!IsLiveToggleOwner(owner, attachment) || isCurrent?.Invoke() == false)
            {
                throw new StaleHistoryException(_retiredObjectMessage);
            }
            if (ToggleStateRevision(owner) != revision || ReadToggleState(owner, member) != state)
            {
                throw new StaleHistoryException("The application changed this toggle state during the edit.");
            }
        }
    }

    private readonly record struct ToggleState(bool? Live, bool? Saved);
    private readonly record struct ToggleStateBasis(long Revision, ToggleState State);
}
