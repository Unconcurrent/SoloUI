using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Platform.Headless;

internal abstract partial class HeadlessSurface
{
    private (HeadlessSurface? Target, DragSessionId Session, LocalTextTransfer? Transfer) _pairedTextDrop;

    private void RecordPairedTextDrop(HeadlessSurface target, DragSessionId session, IncomingTextDrag pair)
    {
        if (ReferenceEquals(OutgoingDragData, pair.Offer))
        {
            _pairedTextDrop = (target, session, pair.Transfer);
        }
    }

    // This simulates a provider finishing the actual destination session, separate from a bare native result.
    internal void EndLocalTextDrag(HeadlessSurface target, DragSessionId session, DragEffects effect)
    {
        if (!ReferenceEquals(_pairedTextDrop.Target, target) || _pairedTextDrop.Session != session) { return; }
        FinishOutgoingDrag(new Result<DragEffects, PlatformException>(effect),
            effect == DragEffects.Move ? _pairedTextDrop.Transfer : null);
    }

    private sealed record IncomingTextDrag(HeadlessSurface Source, DragData Offer, TextMoveSource Move, LocalTextTransfer Transfer);
}
