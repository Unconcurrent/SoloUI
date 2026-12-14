using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _contextMenuMember =
        Control.DesignInfo.Members.Single(member => member.Name == nameof(Control.ContextMenu));
    private const string _unavailableContextMenu = "Choose a registered or authored menu that is closed and unmounted, or None.";
    private ContextMenuRow? _contextMenuRow;

    private bool TryAddContextMenuRow(object owner, DesignMember member, IDesignContent entry, StackPanel section)
    {
        if (!ReferenceEquals(member, _contextMenuMember) || owner is not Control target) { return false; }
        _contextMenuRow = new(this, target, entry, section);
        return true;
    }

    private void OnInspectorContextMenuChanged(Control owner)
    {
        _contextMenuRow?.RefreshOwner(owner);
        RefreshSemanticToolboxCue();
        QueueMenuContextRefresh();
    }

    private bool HasContextMenuSource(ContextMenu menu) => _document.Find(menu) is not null
        ? _document.IsIncluded(menu)
        : _catalog.TryExternalResource(menu, out _);

    private bool CanUseContextMenu(ContextMenu? menu, bool requireSource)
    {
        if (menu is null) { return true; }
        if (menu.IsDisposingOrDisposed || menu.Parent is not null || menu.Window is not null ||
            menu.Surface is not null || menu.ShowingPopup is not null)
        {
            return false;
        }
        if (_document.Find(menu) is not null)
        {
            return _document.IsIncluded(menu) && !_document.Content.Any(relation => IsContextMenuOwner(relation, menu));
        }
        return !requireSource || _catalog.TryExternalResource(menu, out _);
    }

    private static bool IsContextMenuOwner(DesignContentRelation relation, ContextMenu menu) => relation.Member switch
    {
        IDesignItems => relation.Value is IEnumerable<object> children && children.Any(child => ReferenceEquals(child, menu)),
        IDesignContent { Kind: DesignContentKind.Slot } => ReferenceEquals(relation.Value, menu),
        _ => false,
    };

    private bool IsCurrentContextMenuOwner(Control owner, int attachment) => owner.Attachment == attachment &&
        _original.Host == _showing && !_showing.IsRetiring && IsLiveAuthoringOwner(owner);

    private ContextMenuState ReadContextMenu(Control owner) =>
        new(owner.ContextMenu, _document.Relationship(owner, _contextMenuMember));

    private static bool SameContextMenuState(ContextMenuState left, ContextMenuState right) =>
        ReferenceEquals(left.Live, right.Live) && (left.Recorded is null) == (right.Recorded is null) &&
        ReferenceEquals(left.Recorded?.Value, right.Recorded?.Value);

    private bool EditContextMenu(Control owner, IDesignContent entry, ContextMenu? menu, int attachment, Action<string> showError)
    {
        try
        {
            var before = ReadContextMenu(owner);
            var after = new ContextMenuState(menu, new(owner, _contextMenuMember, menu));
            if (!SameContextMenuState(before, after))
            {
                PublishContextMenu(owner, entry, attachment, after);
                RecordEdit(session => session.ReplayContextMenu(owner, entry, attachment, after, before),
                    session => session.ReplayContextMenu(owner, entry, attachment, before, after));
            }
            showError(string.Empty);
            return true;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            showError(error.Message);
            return false;
        }
    }

    private void ReplayContextMenu(Control owner, IDesignContent entry, int attachment, ContextMenuState expected, ContextMenuState next)
    {
        VerifyHistoryOwner(owner);
        if (!SameContextMenuState(ReadContextMenu(owner), expected))
        {
            throw new StaleHistoryException("The context menu reference changed outside the designer.");
        }
        PublishContextMenu(owner, entry, attachment, next);
    }

    private void PublishContextMenu(Control owner, IDesignContent entry, int attachment, ContextMenuState next)
    {
        if (!IsCurrentContextMenuOwner(owner, attachment)) { throw new StaleHistoryException(_retiredObjectMessage); }
        if (!CanUseContextMenu(next.Live, requireSource: false) ||
            !CanUseContextMenu(next.Recorded?.Value as ContextMenu, requireSource: true))
        {
            throw new StaleHistoryException(_unavailableContextMenu);
        }
        if (!ReferenceEquals(owner.ContextMenu, next.Live)) { entry.Assign(owner, next.Live); }
        _document.RestoreContent(owner, _contextMenuMember, next.Recorded);
        QueueMenuContextRefresh();
    }

    private readonly record struct ContextMenuState(ContextMenu? Live, DesignContentRelation? Recorded);
}
