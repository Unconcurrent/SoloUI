using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _splitFirstSlot =
        SplitView.DesignInfo.Members.Single(static member => member.Name == nameof(SplitView.First));
    private static readonly DesignMember _splitSecondSlot =
        SplitView.DesignInfo.Members.Single(static member => member.Name == nameof(SplitView.Second));
    private readonly MenuCommandButton _replaceSplitContent = new()
    {
        Name = "ReplaceSplitContent",
        Text = "Replace content",
        Style = ButtonStyle.Ghost,
        Visible = false,
    };
    private readonly MenuItem _replaceEnclosing = new("Enclosing slot") { Name = "ReplaceSplitEnclosing" };
    private SplitView? _splitContentOwner;
    private int _splitContentAttachment;
    private int _ownedContentSelectionRevision;
    private SplitContentChoices? _splitContentChoices;

    private static SplitPane? SplitPaneForSlot(Control owner, DesignMember member) => owner is SplitView split
        ? ReferenceEquals(member, _splitFirstSlot) ? split.DesignPane(first: true)
        : ReferenceEquals(member, _splitSecondSlot) ? split.DesignPane(first: false) : null
        : null;

    private static DesignMember? ReadChildSlotMember(Control owner, Control child)
    {
        if (owner is not SplitView split) { return GuardedContentMember(owner); }
        if (ReferenceEquals(child.Parent, split.DesignPane(first: true))) { return _splitFirstSlot; }
        return ReferenceEquals(child.Parent, split.DesignPane(first: false)) ? _splitSecondSlot : null;
    }

    private static bool SplitPaneResultMatches(OwnedContentBasis basis, Control? child) =>
        basis.Pane is not { } pane ||
        pane.PublicChildrenRevision == unchecked(basis.PaneRevision + (basis.Child is null ? 0 : 1) + (child is null ? 0 : 1));

    private OwnedSlotClone? ReadOwnedSlotClone(object owner, DesignMember member)
    {
        if (ReferenceEquals(member, _titleBarContentSlot)) { return ReadTitleBarClone(owner); }
        if (ReferenceEquals(member, _tabContentSlot))
        {
            if (_ownedContentSelection is not { Child: null } tab || !ReferenceEquals(tab.Owner, owner) ||
                !ReferenceEquals(tab.Member, member))
            {
                throw new OwnedContentChangedException();
            }
            VerifyOwnedContentStart(tab);
            return new(tab, _ownedContentSelectionRevision);
        }
        if (owner is not SplitView split || !IsSplitSlot(member)) { return null; }
        if (!ReferenceEquals(_splitContentOwner, split) || !IsOwnedContentOwner(split, _splitContentAttachment))
        {
            throw new OwnedContentChangedException();
        }
        var basis = ReadOwnedContent(split, member);
        VerifyOwnedContentStart(basis);
        return new(basis, _ownedContentSelectionRevision);
    }

    private static bool IsSplitSlot(DesignMember member) =>
        ReferenceEquals(member, _splitFirstSlot) || ReferenceEquals(member, _splitSecondSlot);

    private void VerifyOwnedSlotClone(OwnedSlotClone? clone, object? added = null, int? oldParentRevision = null)
    {
        if (clone is not { } operation) { return; }
        if (operation.SelectionRevision != _ownedContentSelectionRevision) { throw new OwnedContentChangedException(); }
        if (added is Control child && oldParentRevision is int revision)
        {
            VerifyOwnedContentResult(operation.Basis, child, unchecked(revision + 1));
        }
        else { VerifyOwnedContentStart(operation.Basis); }
    }

    private void SelectSplitContent(object selected)
    {
        _splitContentChoices = null;
        _splitContentOwner = selected is SplitView split && IsLiveAuthoringOwner(split) ? split : null;
        _splitContentAttachment = _splitContentOwner?.Attachment ?? 0;
    }

    private void BuildSplitContentChoices()
    {
        _replaceSplitContent.Choices.Name = "SplitContentChoices";
        _replaceSplitContent.OpenChoices = OpenSplitContentChoices;
        var first = new MenuItem("First pane") { Name = "ReplaceSplitFirst" };
        var second = new MenuItem("Second pane") { Name = "ReplaceSplitSecond" };
        first.Click += (_, _) => ChooseSplitContent(_splitContentChoices?.First);
        second.Click += (_, _) => ChooseSplitContent(_splitContentChoices?.Second);
        _replaceEnclosing.Click += (_, _) => ChooseSplitContent(_splitContentChoices?.Enclosing);
        _replaceSplitContent.Choices.Controls.Add(first);
        _replaceSplitContent.Choices.Controls.Add(second);
        _replaceSplitContent.Choices.Controls.Add(_replaceEnclosing);
    }

    private ValueTask OpenSplitContentChoices(InvocationContext invocation)
    {
        if (!CanUseInspectorActions()) { return default; }
        var menu = _replaceSplitContent.Choices;
        if (menu.IsOpen || _splitContentOwner is not { } split || ReadOwnedReplacementType() is not { } table) { return default; }
        if (!IsOwnedContentOwner(split, _splitContentAttachment))
        {
            ReportOwnedContentRefusal(new OwnedContentChangedException());
            return default;
        }

        var chooser = _replaceSplitContent;
        int revision = _ownedContentSelectionRevision;
        var first = ReadOwnedContent(split, _splitFirstSlot);
        var second = ReadOwnedContent(split, _splitSecondSlot);
        var enclosing = _ownedContentClearSelection;
        _replaceEnclosing.Visible = enclosing.HasValue;
        bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
        var result = OpenInspectorChoices(menu, chooser, keyboard, invocation);
        if (!result.IsSuccess) { _status.Text = result.Error.Message; }
        else if (menu.ShowingPopup is { IsOpen: true } popup)
        {
            if (revision != _ownedContentSelectionRevision) { menu.Close(); return default; }
            _splitContentChoices = new(popup, revision, table, first, second, enclosing);
            popup.Closed += (_, _) =>
            {
                if (ReferenceEquals(_splitContentChoices?.Popup, popup)) { _splitContentChoices = null; }
                return default;
            };
        }
        return default;
    }

    private ValueTask ChooseSplitContent(OwnedContentBasis? basis)
    {
        var choices = _splitContentChoices;
        _splitContentChoices = null;
        return choices is { Popup.IsOpen: true } opened && basis is { } slot &&
            ReferenceEquals(opened.Popup, _replaceSplitContent.Choices.ShowingPopup) &&
            ReferenceEquals(opened.Table, ReadOwnedReplacementType())
            ? ReplaceOwnedContent(slot, opened.Table, opened.SelectionRevision)
            : default;
    }

    private sealed record SplitContentChoices(Popup Popup, int SelectionRevision, DesignTable Table,
        OwnedContentBasis First, OwnedContentBasis Second, OwnedContentBasis? Enclosing);

    private readonly record struct OwnedSlotClone(OwnedContentBasis Basis, int SelectionRevision);
}
