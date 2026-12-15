using System.Drawing;
using SoloUI.Platform;

namespace SoloUI;

public partial class Popup
{
    private Control? _menuPresentationAnchor;
    private bool _replacingMenu;
    private bool RejectsNewChildren => _closing || _replacingMenu;

    // Menu bars keep the current grab and replace its contents when keyboard navigation changes the title.
    internal Result<PlatformException> ReplaceBorrowedMenu(Control previous, Control next, Control anchor, Action commit)
    {
        if (_replacingMenu || _root is not { Host: { Native: IPlatformPopup native, IsRetiring: false } host } root ||
            !HasMenuPresentation(root, host, previous, anchor) || AdoptionRefusal(next) is not null)
        {
            return new(new PlatformException("The current menu presentation cannot switch titles."));
        }

        bool replaced = false;
        _replacingMenu = true;
        try
        {
            BorrowPart(next).ThrowIfAny();
            var size = Padding.Outset(next.Measure(new SizeF(float.PositiveInfinity, float.PositiveInfinity)));
            if (!HasMenuPresentation(root, host, previous, anchor) || next.Parent != this)
            {
                return new(new PlatformException("The menu presentation ended while preparing the next title."));
            }

            var failures = default(CleanupFailures);
            while (_children.Count > 0)
            {
                failures.Add(_children[^1].CloseForCapturing(PopupCloseReason.OwnerClosed));
            }

            failures.ThrowIfAny();
            if (!HasMenuPresentation(root, host, previous, anchor) || next.Parent != this)
            {
                return new(new PlatformException("The menu presentation ended while retiring its submenus."));
            }

            var position = anchor.WindowOrigin;
            var location = new RectangleF(position, anchor.LocalBounds.Size);
            var placement = new PopupPlacement(DisplayedAnchor(root.Owner.OwnSurface, location),
                new SizeF(Math.Max(1, size.Width), Math.Max(1, size.Height)), PopupSide.Below, PopupAlignment.Start,
                _adjustments, true);
            var issued = native.Reposition(host.NativePlacement(placement));
            if (!issued.IsSuccess)
            {
                return issued;
            }

            _menuPresentationAnchor = anchor;
            host.PopupOpener = new(anchor);
            RememberPlacement(placement);
            RememberAnchor(anchor, root.Owner.OwnSurface);
            _borrowedContent = next;
            replaced = true;
            commit();
            failures.Add(RemoveChildCapturing(previous));
            failures.Capture((Root: root, Next: next), static state => state.Root.SetFocus(state.Next));
            failures.Capture(this, static popup => popup.Invalidate(Affects.Measure | Affects.Paint));
            failures.ThrowIfAny();
            return default;
        }
        finally
        {
            _replacingMenu = false;
            if (!replaced && next.Parent == this)
            {
                RemoveChildCapturing(next).ThrowIfAny();
            }
        }
    }

    private bool HasMenuPresentation(SurfaceRoot root, WindowHost host, Control previous, Control anchor) =>
        _root == root && root.Host == host && !host.IsRetiring && OpenGrabs && !_closing &&
        _borrowedContent == previous && previous.Parent == this && anchor.Surface == root.Owner.OwnSurface &&
        anchor.CanTakeInput;
}
