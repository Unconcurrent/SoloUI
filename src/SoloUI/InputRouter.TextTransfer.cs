using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Platform;
using SoloUI.Text;

namespace SoloUI;

internal sealed partial class InputRouter
{
    private static bool RequestsStockTextMove(DragInput drag) =>
        (drag.AllowedEffects & DragEffects.Move) != 0 && (drag.SuggestedEffect == DragEffects.Move ||
            drag.SuggestedEffect == DragEffects.None && (drag.Modifiers & KeyModifiers.Shift) != 0);

    private static bool CommitTextTransfer(DragInput drag, TextField target, LocalTextTransfer transfer,
        Func<int?> currentOffset, Action committed, LocalTextRotation? nativeTicket)
    {
        bool matches = nativeTicket is null
            ? drag.DroppedEffect == DragEffects.Move && ReferenceEquals(drag.TextTransfer, transfer)
            : drag.DroppedEffect == DragEffects.Copy && ReferenceEquals(drag.LocalTextRotation, nativeTicket) &&
                ReferenceEquals(nativeTicket.Transfer, transfer);
        return matches && drag.Data is { HasFiles: false, Text.Length: > 0 } data &&
            transfer.CanInsert(target) && target.Focus() &&
            target.Editing.InsertTransferredText(transfer, data.Text, currentOffset, committed, nativeTicket);
    }
}
