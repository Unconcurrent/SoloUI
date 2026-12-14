using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private SplitDividerPress? _splitDividerPress;

    private bool HandleSplitDividerPointer(PointerEventArgs pointer, DesignSurface surface)
    {
        if (_splitDividerPress is { } active)
        {
            if (active.Gesture.Matches(pointer))
            {
                ContinueSplitDivider(active, pointer);
                return true;
            }
            StopSplitDivider();
        }

        if (_layout is not null || _revealPress is not null ||
            pointer is not { Button: PointerButton.Left, Buttons: PointerButtons.Left, Modifiers: KeyModifiers.None } ||
            HitsLayoutHandle(pointer.WindowPosition) || surface.HitTest(pointer.WindowPosition) is not SplitterBar divider ||
            !ReferenceEquals(divider.Surface?.Router.Capture, divider) ||
            !ReadSplitDivider(divider, out var target) || surface.TrackPointerGesture(pointer) is not { } gesture)
        {
            return false;
        }

        if (_toolboxPress is not null || surface.HasLiveToolboxDrag) { return true; }
        ClearRevealNavigation();
        _splitDividerPress = new(divider, gesture, target, _showing.Root.FocusEpoch, _revealRevision);
        divider.BeginDividerDrag(pointer);
        return true;
    }

    private bool ReadSplitDivider(SplitterBar divider, out RevealTarget target)
    {
        var owner = divider.SplitOwner;
        target = default;
        if (owner.GetType() != typeof(SplitView) || owner.First is not { } first || owner.Second is not { } second) { return false; }
        var basis = new SplitDividerBasis(owner, first, second, owner.Attachment, owner.DesignOrientationRevision,
            first.Attachment, second.Attachment);
        target = new(divider, basis, RevealKind.Divider, divider.Attachment, 0);
        return IsRevealTargetCurrent(target) && RevealBounds(target) is not null;
    }

    private void ContinueSplitDivider(SplitDividerPress press, PointerEventArgs pointer)
    {
        if (!press.Divider.IsDragging) { return; }
        _showing.Frame.SettleCurrentLayout(_showing.Root);
        if (!ReferenceEquals(_splitDividerPress, press)) { return; }
        if (!press.Gesture.Matches(pointer) || !IsSplitDividerCurrent(press))
        {
            press.Divider.EndDividerDrag();
            return;
        }
        if (pointer.Button == PointerButton.Left && (pointer.Buttons & PointerButtons.Left) == 0)
        {
            StopSplitDivider();
            PublishRevealFocus(press.Target, press.Epoch, press.Revision);
        }
        else if (pointer.Button == PointerButton.None && (pointer.Buttons & PointerButtons.Left) != 0)
        {
            press.Divider.MoveDividerDrag(pointer);
        }
    }

    private bool IsSplitDividerCurrent(SplitDividerPress press) =>
        _showing.Root.FocusEpoch == press.Epoch && IsRevealTargetCurrent(press.Target) && RevealBounds(press.Target) is not null;

    private void RefreshSplitDividerPress()
    {
        if (_splitDividerPress is { Divider.IsDragging: true } press && (!press.Gesture.IsActive || !IsSplitDividerCurrent(press)))
        {
            press.Divider.EndDividerDrag();
        }
    }

    private bool CancelHeldSplitDivider(KeyEventArgs args, bool intercepted = false)
    {
        if (args is not { Key: Key.Escape, Modifiers: KeyModifiers.None, IsDown: true, IsRepeat: false } ||
            (args.Handled && !intercepted) || _splitDividerPress is not { Gesture.IsActive: true, Divider.IsDragging: true } press)
        {
            return false;
        }
        args.Handled = true;
        press.Divider.EndDividerDrag();
        return true;
    }

    private void StopSplitDivider()
    {
        var press = _splitDividerPress;
        _splitDividerPress = null;
        press?.Divider.EndDividerDrag();
    }

    private static ValueTask StepRevealDivider(SplitterBar divider, Key key)
    {
        divider.StepDivider(divider.DividerKeyDirection(key));
        return default;
    }

    private sealed record SplitDividerBasis(SplitView Owner, Control First, Control Second, int OwnerAttachment,
        int OrientationRevision, int FirstAttachment, int SecondAttachment)
    {
        internal bool IsCurrent(SplitterBar divider) => ReferenceEquals(divider.Parent, Owner) &&
            Owner.Attachment == OwnerAttachment && Owner.DesignOrientationRevision == OrientationRevision &&
            Owner.HasVisibleSplitter && ReferenceEquals(Owner.First, First) && ReferenceEquals(Owner.Second, Second) &&
            First.Attachment == FirstAttachment && Second.Attachment == SecondAttachment;
    }

    private sealed record SplitDividerPress(SplitterBar Divider, DesignPointerGesture Gesture, RevealTarget Target,
        int Epoch, int Revision);
}
