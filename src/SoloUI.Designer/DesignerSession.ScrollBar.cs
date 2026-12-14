using SoloUI.Controls;
using ScrollField = SoloUI.Controls.ScrollBar.DesignField;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember[] _scrollBarMembers = Enum.GetNames<ScrollField>()
        .Select(name => ScrollBar.DesignInfo.Members.Single(member => member.Name == name)).ToArray();
    private readonly List<ScrollBarRow> _scrollBarRows = [];

    private static DesignMember ScrollBarMember(ScrollField field) => _scrollBarMembers[(int)field];

    private bool TryAddStandaloneScrollBarRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not ScrollBar { IsInternalChild: false } bar) { return false; }
        int index = Array.IndexOf(_scrollBarMembers, member);
        if (index < 0) { return false; }
        var field = (ScrollField)index;
        try
        {
            var registered = _catalog.UsesStockSingleEditor ? null
                : _catalog.CreateEditor(typeof(float), ReadLiveScrollDeclaration(bar, field) ?? entry.Read(bar), false);
            _scrollBarRows.Add(new(this, bar, field, entry, section, registered));
        }
        catch (ArgumentException failure)
        {
            section.Controls.Add(new Label { Text = member.Name + ": " + failure.Message });
        }
        return true;
    }

    private void OnInspectorStandaloneScrollBarChanged(ScrollBar bar)
    {
        foreach (var row in _scrollBarRows) { row.RefreshOwner(bar); }
    }

    private static float? ReadLiveScrollDeclaration(ScrollBar bar, ScrollField field) =>
        ((IDesignValue)ScrollBarMember(field)).TryReadDeclared(bar, out var value) ? (float?)value : null;

    private float? ReadSavedScrollDeclaration(ScrollBar bar, ScrollField field) =>
        _document.Declaration(bar, ScrollBarMember(field))?.Value as float?;

    private ScrollBarBasis ReadScrollBarBasis(ScrollBar bar, ScrollField field)
    {
        if (field == ScrollField.SmallChange)
        {
            return new(default, bar.SmallChange, new(Step: ReadSavedScrollDeclaration(bar, field)), bar.DesignStepRevision);
        }
        var saved = new ScrollBarSaved(ReadSavedScrollDeclaration(bar, ScrollField.Minimum),
            ReadSavedScrollDeclaration(bar, ScrollField.Maximum), ReadSavedScrollDeclaration(bar, ScrollField.ViewportSize),
            ReadSavedScrollDeclaration(bar, ScrollField.Value));
        return new(bar.LiveDesignRange, 0, saved, bar.DesignRangeRevision);
    }

    private float PredictScrollBarStartup(ScrollBar bar)
    {
        var range = ScrollBar.DesignRange.Default;
        DesignDeclaration? Read(DesignMember member) => _document.Declaration(bar, member);
        foreach (var member in ScrollBar.DesignInfo.InitializationOrder(Read))
        {
            int index = Array.IndexOf(_scrollBarMembers, member);
            if (index >= 0 && (ScrollField)index != ScrollField.SmallChange && Read(member)?.Value is float request)
            {
                range = range.Apply((ScrollField)index, request);
            }
        }
        return range.Effective;
    }

    private bool EditStandaloneScrollBar(ScrollBar bar, ScrollField field, float? request, int attachment,
        Func<bool> isCurrent, Action<string> showError)
    {
        try
        {
            var before = ReadScrollBarBasis(bar, field);
            var live = field == ScrollField.SmallChange
                ? before with { Step = ScrollBar.ValidateDesignValue(field, request ?? ScrollBar.DefaultDesignValue(field)) }
                : before with { Range = before.Range.Apply(field, request) };
            float? declaration = field != ScrollField.Value && request == ScrollBar.DefaultDesignValue(field) ? null : request;
            var after = live with { Saved = before.Saved.With(field, declaration) };
            if (after != before)
            {
                PublishStandaloneScrollBar(bar, field, attachment, before, after, isCurrent);
                RecordEdit(session => session.PublishStandaloneScrollBar(bar, field, attachment, after, before),
                    session => session.PublishStandaloneScrollBar(bar, field, attachment, before, after));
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

    private void PublishStandaloneScrollBar(ScrollBar bar, ScrollField field, int attachment,
        ScrollBarBasis expected, ScrollBarBasis desired, Func<bool>? isCurrent = null)
    {
        VerifyStandaloneScrollBar(bar, attachment, isCurrent);
        var current = ReadScrollBarBasis(bar, field);
        if (current with { Revision = expected.Revision } != expected || isCurrent is not null && current.Revision != expected.Revision)
        {
            throw new StaleHistoryException("The live or saved scrollbar state changed.");
        }

        int revision = current.Revision;
        if (current.Range != desired.Range || current.Step != desired.Step)
        {
            revision = unchecked(revision + 1);
            if (field == ScrollField.SmallChange) { bar.SmallChange = desired.Step; }
            else { bar.RestoreDesignRange(field, desired.Range); }
        }
        VerifyStandaloneScrollBar(bar, attachment, isCurrent);
        if (ReadScrollBarBasis(bar, field) != desired with { Saved = current.Saved, Revision = revision })
        {
            throw new StaleHistoryException("The application changed the scrollbar during the edit.");
        }

        var member = ScrollBarMember(field);
        _document.Restore(bar, member, desired.Saved.Read(field) is float value ? new(bar, member, value) : null);
        OnInspectorStandaloneScrollBarChanged(bar);
    }

    private void VerifyStandaloneScrollBar(ScrollBar bar, int attachment, Func<bool>? isCurrent)
    {
        if (!IsActive || _showing.IsRetiring || bar.IsInternalChild || bar.Attachment != attachment ||
            !IsLiveMemberOwner(bar, null) || isCurrent?.Invoke() == false)
        {
            throw new StaleHistoryException(_retiredObjectMessage);
        }
    }

    private readonly record struct ScrollBarBasis(ScrollBar.DesignRange Range, float Step, ScrollBarSaved Saved, int Revision);

    private readonly record struct ScrollBarSaved(
        float? Minimum = null, float? Maximum = null, float? Viewport = null, float? Request = null, float? Step = null)
    {
        internal float? Read(ScrollField field) => field switch
        {
            ScrollField.Minimum => Minimum,
            ScrollField.Maximum => Maximum,
            ScrollField.ViewportSize => Viewport,
            ScrollField.Value => Request,
            _ => Step,
        };

        internal ScrollBarSaved With(ScrollField field, float? value) => field switch
        {
            ScrollField.Minimum => this with { Minimum = value },
            ScrollField.Maximum => this with { Maximum = value },
            ScrollField.ViewportSize => this with { Viewport = value },
            ScrollField.Value => this with { Request = value },
            _ => this with { Step = value },
        };
    }
}
