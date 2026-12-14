using SoloUI.Controls;

namespace SoloUI.Text;

// This is the provider's private ticket for one Position. Its guard must not dispatch callbacks.
internal sealed class LocalTextRotation(TextMoveSource source, Func<bool> validateCommit, bool sameEditorOnly = false)
{
    internal TextMoveSource Source { get; } = source;
    internal bool WasConsumed { get; private set; }
    internal LocalTextTransfer? Transfer { get; private set; }
    internal bool HasCommittedDrop => WasConsumed || Transfer is { HasInsertion: true };

    internal bool AllowsTarget(TextField target) => !sameEditorOnly || Source.IsForEditor(target);

    internal LocalTextTransfer? AdmitTransfer(TextField target)
    {
        var transfer = Transfer ??= new(Source);
        return transfer.CanInsert(target) ? transfer : null;
    }

    internal bool TrySealTransfer() =>
        Transfer is { HasInsertion: true } transfer && Source.TrySealTransfer(transfer);

    internal bool CanCommit() => !HasCommittedDrop && validateCommit();

    internal void Consume()
    {
        WasConsumed = true;
        Source.Retire();
    }
}
