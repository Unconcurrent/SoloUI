using SoloUI.Input;

namespace SoloUI.Platform.X11;

internal static class X11DragProtocol
{
    internal static DragEffects Available(int version, DragEffects allowed) =>
        version >= 5 ? allowed : allowed & ~DragEffects.Move;

    internal static DragEffects AcceptStatus(int version, DragEffects allowed, DragEffects proposed,
        bool accepted, DragEffects action) =>
        accepted && action is DragEffects.Copy or DragEffects.Move or DragEffects.Link &&
            (action == proposed || action == DragEffects.Copy) && (action & Available(version, allowed)) != 0
            ? action : DragEffects.None;

    internal static DragEffects Settle(int version, DragEffects negotiated, bool success, DragEffects performed,
        bool ownsSelection)
    {
        if (!ownsSelection) { return DragEffects.None; }
        // Before version 5 Finished only releases the source. It carries no
        // trustworthy success or action, so a destructive Move was never offered.
        if (version < 5) { return Available(version, negotiated); }
        return success && performed == negotiated ? performed : DragEffects.None;
    }
}
