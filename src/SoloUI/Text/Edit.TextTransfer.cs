using SoloUI.Controls;

namespace SoloUI.Text;

public sealed partial class Edit
{
    private static readonly object _transferredDeletionOrigin = new();

    internal bool InsertTransferredText(LocalTextTransfer transfer, string text, Func<int?> admittedOffset, Action committed,
        LocalTextRotation? nativeTicket = null)
    {
        if (_readOnly || !TryTarget(out var target) || target.Owner is not TextField field) { return false; }
        EnsureRange(target);
        if (admittedOffset() is not { } offset || !transfer.TryBeginInsertion(field, text) || nativeTicket?.CanCommit() == false)
        {
            return false;
        }
        return Replace(target, new(offset, offset, TextAffinity.Forward), text, grouped: false, committed: () =>
        {
            transfer.RecordInsertion(field, offset, text);
            committed();
        }) == Replacement.ContentChanged;
    }

    internal void DeleteTransferredText(int offset, int length)
    {
        BreakGroup();
        // The held source can be unfocused. Rebase its remembered caret as an external edit and still record Undo.
        _ = Document.ReplaceFromEditor(offset, length, [], new(_transferredDeletionOrigin, 0));
    }
}
