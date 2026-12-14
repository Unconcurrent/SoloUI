using SoloUI.Controls;

namespace SoloUI.Text;

// Providers associate only their exact live local offer with this receipt.
internal sealed class TextMoveSource(TextField field, TextSelectionMember member, int start, string text)
{
    private Source? _source = new(field, member, field.Attachment, field.Surface, member.Source.Revision, start, text);
    private WindowHost? _host = field.Surface?.Host;
    private bool _live;
    private LocalTextTransfer? _transfer;
    private LocalTextTransfer? _sealedTransfer;
    private bool _sealedExternalMove;

    internal void Activate()
    {
        if (_source is not null && _sealedTransfer is null && !_sealedExternalMove) { _live = true; }
    }

    internal void Retire()
    {
        _live = false;
        _source = null;
        _host = null;
        _transfer = null;
        _sealedTransfer = null;
        _sealedExternalMove = false;
    }

    internal bool IsFor(TextDocument document) => _live && ReferenceEquals(_source?.Field.Document, document);

    internal bool IsForEditor(TextField field) => _live && ReferenceEquals(_source?.Field, field);

    internal bool MatchesText(string? text) => _source is { } source &&
        string.Equals(source.Text, text, StringComparison.Ordinal);

    internal bool TryArrange(TextDocument document, int destination, out TextRotation rotation, out int caret)
    {
        rotation = default;
        caret = 0;
        if (_transfer is not null || !IsFor(document) || _source is not { } source ||
            source.Field is not { ReadOnly: false, CanOfferTextDrag: true, CanTakeInput: true } field ||
            field.Attachment != source.Attachment || field.Surface != source.Surface || document.Revision != source.Revision)
        {
            return false;
        }

        int start = source.Start;
        int end = start + source.Text.Length;
        var member = source.Member;
        if (!ReferenceEquals(member.Source, document) ||
            (uint)destination > (uint)document.Length || destination >= start && destination <= end ||
            member.Align(start, TextAffinity.Forward) != start || member.Align(end, TextAffinity.Backward) != end ||
            member.Align(destination, TextAffinity.Forward) != destination)
        {
            return false;
        }

        rotation = destination < start ? new(destination, start, end) : new(start, end, destination);
        caret = destination < start ? destination + source.Text.Length : destination;
        return true;
    }

    internal bool Matches(TextDocument document)
    {
        if (_source is not { } source) { return false; }
        using var read = document.Read();
        return source.Text.AsSpan().SequenceEqual(read.Span.Slice(source.Start, source.Text.Length));
    }

    internal bool CanTransferTo(LocalTextTransfer transfer, TextField target)
    {
        if (!TryGetTransferSource(transfer, out var source) || ReferenceEquals(source.Field.Document, target.Document) ||
            _host is not { } host || target.Surface?.Host?.Application != host.Application)
        {
            return false;
        }
        return target.CanOfferTextDrag && target.CanReceiveTextDrop &&
            (target.Editing.Multiline || !HardLineBreak.Contains(source.Text));
    }

    internal bool TryClaimTransfer(LocalTextTransfer transfer, TextField target, string text)
    {
        if (!CanTransferTo(transfer, target) || _source is not { } source || !string.Equals(source.Text, text, StringComparison.Ordinal) ||
            !Matches(source.Field.Document))
        {
            return false;
        }
        _transfer = transfer;
        return true;
    }

    internal void DeleteTransferredRange(LocalTextTransfer transfer)
    {
        if (!ReferenceEquals(_transfer, transfer) || !TryGetTransferSource(transfer, out var source, allowSealed: true) ||
            !Matches(source.Field.Document))
        {
            return;
        }
        Retire();
        source.Field.Editing.DeleteTransferredText(source.Start, source.Text.Length);
    }

    // A checked provider Finish closes admission. Only the original UI continuation can take this pair.
    internal bool TrySealTransfer(LocalTextTransfer transfer)
    {
        if (!_live || !ReferenceEquals(_transfer, transfer)) { return false; }
        _live = false;
        _sealedTransfer = transfer;
        return true;
    }

    internal void ConfirmSealedTransfer() => _sealedTransfer?.Confirm();

    internal bool CanOfferExternalMove() =>
        _live && _transfer is null && TryGetCurrentSource(out var source) && Matches(source.Field.Document);

    internal bool TrySealExternalMove()
    {
        if (!CanOfferExternalMove()) { return false; }
        _live = false;
        _sealedExternalMove = true;
        return true;
    }

    internal void ConfirmSealedExternalMove()
    {
        if (!_sealedExternalMove) { return; }
        _sealedExternalMove = false;
        if (TryGetCurrentSource(out var source) && Matches(source.Field.Document))
        {
            Retire();
            source.Field.Editing.DeleteTransferredText(source.Start, source.Text.Length);
        }
    }

    private bool TryGetTransferSource(LocalTextTransfer transfer, out Source source, bool allowSealed = false)
    {
        bool active = _live || allowSealed && ReferenceEquals(_sealedTransfer, transfer);
        if (active && (_transfer is null || ReferenceEquals(_transfer, transfer))) { return TryGetCurrentSource(out source); }
        source = default;
        return false;
    }

    private bool TryGetCurrentSource(out Source source)
    {
        source = _source.GetValueOrDefault();
        if (_source is null || source.Field is not { ReadOnly: false, CanOfferTextDrag: true, CanTakeInput: true } field ||
            field.Attachment != source.Attachment || field.Surface != source.Surface || field.Surface?.Host != _host ||
            field.Document.Revision != source.Revision ||
            !ReferenceEquals(source.Member.Source, field.Document) || !TextHistory.CanRecord(source.Text.Length, 0))
        {
            return false;
        }

        int end = source.Start + source.Text.Length;
        return source.Member.Align(source.Start, TextAffinity.Forward) == source.Start &&
            source.Member.Align(end, TextAffinity.Backward) == end;
    }

    private readonly record struct Source(TextField Field, TextSelectionMember Member, int Attachment, SurfaceRoot? Surface,
        long Revision, int Start, string Text);
}
