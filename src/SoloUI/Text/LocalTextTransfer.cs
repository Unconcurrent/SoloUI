using SoloUI.Controls;

namespace SoloUI.Text;

// The provider owns this pairing. Only the document commit can record the destination receipt.
internal sealed class LocalTextTransfer(TextMoveSource source)
{
    private Insertion? _insertion;
    private bool _settled;

    internal bool HasInsertion => _insertion.HasValue;

    internal bool CanInsert(TextField target) => !_settled && _insertion is null && source.CanTransferTo(this, target);

    internal bool TryBeginInsertion(TextField target, string text) =>
        CanInsert(target) && source.TryClaimTransfer(this, target, text);

    internal void RecordInsertion(TextField target, int offset, string text)
    {
        _insertion = new(target, target.Surface, target.Surface?.Host, target.Attachment,
            target.Document, target.Document.Revision, offset, text);
    }

    internal void Confirm()
    {
        if (_settled) { return; }
        _settled = true;
        var receipt = _insertion;
        _insertion = null;
        if (receipt is { } inserted && inserted.IsCurrent()) { source.DeleteTransferredRange(this); }
    }

    private readonly record struct Insertion(TextField Target, SurfaceRoot? Surface, WindowHost? Host, int Attachment,
        TextDocument Document, long Revision, int Offset, string Text)
    {
        internal bool IsCurrent()
        {
            if (Target.Surface != Surface || Surface?.Host != Host || Target.Attachment != Attachment ||
                !Target.CanTakeInput || !ReferenceEquals(Target.Document, Document) || Document.Revision != Revision)
            {
                return false;
            }
            using var read = Document.Read();
            return Text.AsSpan().SequenceEqual(read.Span.Slice(Offset, Text.Length));
        }
    }
}
