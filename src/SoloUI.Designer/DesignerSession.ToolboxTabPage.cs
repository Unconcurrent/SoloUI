using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    internal const string ToolboxPageCaption = "Page";
    private static readonly DesignMember _toolboxPageCaptionMember =
        TabPage.DesignInfo.Members.Single(static member => member.Name == nameof(TabPage.Text));
    private readonly Control.DesignProjection _tabReflow = new();

    private SemanticToolboxTarget? ReadToolboxTabTarget(Control hit)
    {
        for (Control? current = hit; current is not null; current = current.Parent)
        {
            if (current is not TabView view) { continue; }
            if (view.GetType() != typeof(TabView) || !IsLiveAuthoringOwner(view) ||
                _catalog.ReadToolboxPreview(TabPage.DesignInfo) is not null) { return null; }
            var projected = view.DesignTabStrip.ProjectAppend(ToolboxPageCaption) ?? _tabReflow.BuildTabAppend(view, ToolboxPageCaption);
            if (projected is not { } shape) { return null; }
            return new(view, _tabPagesMember, shape.Index, view.Attachment, view.DesignPageOrderRevision,
                view.DesignPageMembershipRevision, shape.Header, TabPagePlacement: shape);
        }
        return null;
    }

    private bool PlaceToolboxTabPage(SemanticToolboxTarget target, Func<bool> isCurrent)
    {
        if (target.Owner is not TabView view || target.TabPagePlacement is not { } shape) { return false; }
        var priorPage = view.SelectedPage;
        var priorBody = priorPage?.Content;
        int selectionRevision = view.DesignSelectionRevision;
        var page = new TabPage { Text = ToolboxPageCaption };
        var admission = AdmitTabStructure(view, _tabPagesMember, page);
        Exception? refusal;
        shape.Reflow?.RetainForCommit();
        try
        {
            VerifyToolboxFactory(TabPage.DesignInfo, page);
            if (!isCurrent()) { throw new TabStructureChangedException(); }
            if (TryInsert(view, _tabPagesMember, page, out refusal, shape.Index) is { } position)
            {
                _showing.Frame.SettleCurrentLayout(_showing.Root);
                VerifyTabStructureResult(admission, inserting: true);
                VerifyPlacedToolboxPage(view, page, priorPage, priorBody, selectionRevision, shape);
                PublishToolboxPage(position, page);
                return true;
            }
        }
        catch (InvalidOperationException failure)
        {
            refusal = failure;
        }
        finally { shape.Reflow?.ReleaseFromCommit(); }
        RefuseToolboxPage(view, page, selectionRevision, refusal);
        return false;
    }

    private void PublishToolboxPage(OwnedPosition position, TabPage page)
    {
        var relations = ReadInitialContent(page, TabPage.DesignInfo).ToArray();
        if (ReadPristineToolboxPage(page, relations) is not { } caption) { throw new TabStructureChangedException(); }
        _writer.VerifyReplacement(_document, TabPage.DesignInfo, page, [caption], relations, []);
        _document.Add(page, TabPage.DesignInfo);
        _document.Restore(page, _toolboxPageCaptionMember, caption);
        FinishInsertion(position, [page]);
    }

    private static void VerifyPlacedToolboxPage(TabView view, TabPage page, TabPage? priorPage, Control? priorBody,
        int selectionRevision, TabToolboxProjection shape)
    {
        var selected = priorPage ?? page;
        if (view.Pages[shape.Index] != page || view.SelectedPage != selected || priorPage?.Content != priorBody ||
            view.DesignSelectionRevision != unchecked(selectionRevision + (priorPage is null ? 1 : 0)) ||
            page.Text != ToolboxPageCaption || page.DesignCaptionRevision != 1 || page.Content is not null ||
            page.PublicChildrenRevision != 0 || page.Visible != (priorPage is null) || page.CanClose || page.Icon is not null ||
            !view.DesignTabStrip.MatchesAppend(shape))
        {
            throw new TabStructureChangedException();
        }
    }

    private static DesignDeclaration? ReadPristineToolboxPage(TabPage page, IEnumerable<DesignContentRelation> relations)
    {
        var declarations = new List<DesignDeclaration>();
        ReadOwnedReplacementDeclarations(page, TabPage.DesignInfo, declarations);
        declarations.RemoveAll(static declaration => declaration.Member == _visibleMember);
        return page.DesignCaptionRevision == 1 && page.PublicChildrenRevision == 0 && page.DesignCanCloseRevision == 0 &&
            declarations.Count == 1 && declarations[0].Member == _toolboxPageCaptionMember &&
            !relations.Any(static relation => relation.Value is not null) ? declarations[0] : null;
    }

    private void RefuseToolboxPage(TabView view, TabPage page, int selectionRevision, Exception? failure)
    {
        CleanupFailures cleanup = default;
        if (_document.Find(page) is null && page is { Parent: null, ParentRevision: 0, Window: null, LogicalToolTipOwner: null })
        {
            cleanup.Capture(page, static child => child.Dispose());
        }
        else if (_document.Find(page) is null && page.Parent == view && page.ParentRevision == 1 &&
            view.DesignDeclaredPage != page && page.Visible == (view.SelectedPage == page) &&
            (view.SelectedPage != page || view.DesignSelectionRevision == unchecked(selectionRevision + 1)) &&
            ReadPristineToolboxPage(page, ReadInitialContent(page, TabPage.DesignInfo)) is not null)
        {
            cleanup.Capture((view, page), static entry => entry.view.Pages.Remove(entry.page));
            if (_document.Find(page) is null &&
                page is { Parent: null, ParentRevision: 2, Window: null, LogicalToolTipOwner: null } &&
                ReadPristineToolboxPage(page, ReadInitialContent(page, TabPage.DesignInfo)) is not null)
            {
                cleanup.Capture(page, static child => child.Dispose());
            }
        }
        if (IsActive) { _status.Text = failure?.Message ?? "The tab view did not retain the proposed page."; }
        cleanup.ThrowIfAny();
    }
}
