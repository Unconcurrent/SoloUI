using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Platform;
using SoloUI.Text;

namespace SoloUI;

internal sealed partial class InputRouter
{
    private bool CanReceiveStockDrop(Control control) =>
        control is TextField { CanReceiveTextDrop: true } && CanReceive(control);

    private bool TryHitStockDrop(TextField target, PointF position, out Text.TextHitTest hit)
    {
        hit = default;
        return HitTest(position) == target && target.TryHitTextDrop(position, out hit);
    }

    private DragEffects StockTextEffect(TextField target, out TextMoveSource? source, out LocalTextRotation? rotation,
        out LocalTextTransfer? transfer)
    {
        source = null;
        rotation = null;
        transfer = null;
        if (!_drag.Data.HasText || _drag.Data.HasFiles || _drag.Position == _revokedStockPosition ||
            !TryHitStockDrop(target, _drag.Position, out var hit))
        {
            return DragEffects.None;
        }

        if ((_drag.AllowedEffects & DragEffects.Copy) != 0 && _drag.LocalTextRotation is { } local)
        {
            if (!local.AllowsTarget(target)) { return DragEffects.None; }
            if (local.Source.IsFor(target.Document))
            {
                if (!CanArrangeStockMove(target, local.Source, hit.Index)) { return DragEffects.None; }
            }
            else if ((transfer = local.AdmitTransfer(target)) is null) { return DragEffects.None; }
            source = local.Source;
            rotation = local;
            return DragEffects.Copy;
        }

        return StockTextMoveEffect(target, hit.Index, out source, out transfer);
    }

    private DragEffects StockTextMoveEffect(TextField target, int offset, out TextMoveSource? source, out LocalTextTransfer? transfer)
    {
        source = null;
        transfer = null;
        if (RequestsStockTextMove(_drag))
        {
            if (_drag.LocalTextMove is { } move && move.IsFor(target.Document))
            {
                if (!CanArrangeStockMove(target, move, offset)) { return DragEffects.None; }
                source = move;
                return DragEffects.Move;
            }
            if (_drag.LocalTextMove is { } pairedSource && _drag.TextTransfer is { } paired && paired.CanInsert(target))
            {
                source = pairedSource;
                transfer = paired;
                return DragEffects.Move;
            }
            if (_acceptedDrop.Transfer is not null && _acceptedDrop.Session == _drag.Session) { return DragEffects.None; }
        }
        return _drag.AllowedEffects & DragEffects.Copy;
    }

    private static bool CanArrangeStockMove(TextField target, TextMoveSource move, int offset)
        => target.CanOfferTextDrag && move.TryArrange(target.Document, offset, out _, out _);

    private void ShowStockPreview(TextField? field)
    {
        if (_stockPreview != field) { _stockPreview?.SetTextDropPreview(null); }
        _stockPreview = field;
        field?.SetTextDropPreview(_drag.Position);
    }

    private void CompleteStockTextDrop()
    {
        var drag = _drag;
        var host = _routeHost;
        var route = _routeId;
        if (_acceptedDrop.Target is not TextField target || drag.Arrival is { Refused: true } ||
            !TryHitStockDrop(target, drag.Position, out var hit))
        {
            drag.Arrival?.Refuse();
            return;
        }

        var attachment = target.Attachment;
        bool committed;
        if (_acceptedDrop.Transfer is { } transfer)
        {
            committed = CommitTextTransfer(drag, target, transfer, CurrentOffset, Commit, _acceptedDrop.Rotation);
        }
        else if (_acceptedDrop.Rotation is { } rotation)
        {
            committed = TryCommitLocalRotation(drag, target, hit.Index, rotation, CurrentOffset, Commit);
        }
        else
        {
            committed = drag.DroppedEffect switch
            {
                DragEffects.Move => drag.LocalTextMove is { } move && ReferenceEquals(move, _acceptedDrop.Move) &&
                    CanArrangeStockMove(target, move, hit.Index) && target.Focus() &&
                    target.Editing.MoveDroppedText(move, CurrentOffset, Commit),
                DragEffects.Copy => drag.Data is { HasFiles: false, Text.Length: > 0 } data && target.Focus() &&
                    target.Editing.InsertDroppedText(data.Text, CurrentOffset, Commit),
                _ => false,
            };
        }
        if (!committed) { drag.Arrival?.Refuse(); }

        int? CurrentOffset() => LiveStockDropOffset(drag, target, route, attachment);

        void Commit()
        {
            drag.Arrival?.Start();
            host?.MarkDropDelivered();
        }
    }

    private static bool TryCommitLocalRotation(DragInput drag, TextField target, int offset, LocalTextRotation rotation,
        Func<int?> currentOffset, Action committed) =>
        drag.DroppedEffect == DragEffects.Copy && ReferenceEquals(drag.LocalTextRotation, rotation) &&
        rotation.AllowsTarget(target) && drag.Data is { HasFiles: false } && rotation.Source.MatchesText(drag.Data.Text) &&
        CanArrangeStockMove(target, rotation.Source, offset) && target.Focus() &&
        target.Editing.MoveDroppedText(rotation.Source, currentOffset, committed, rotation);

    private int? LiveStockDropOffset(DragInput drag, TextField target, int route, int attachment) =>
        IsCurrent(route) && _acceptedDrop.Session == drag.Session && _acceptedDrop.Stock &&
        _acceptedDrop.Effect == drag.DroppedEffect &&
        IsCurrentStockMove(drag, target) &&
        ReferenceEquals(_acceptedDrop.Target, target) && target.Attachment == attachment &&
        _surface.FocusedControl == target && drag.Arrival is not { Refused: true } &&
        TryHitStockDrop(target, drag.Position, out var hit) ? hit.Index : null;

    private bool IsCurrentStockMove(DragInput drag, TextField target) => _acceptedDrop.Move is not { } move ||
        target.CanOfferTextDrag && (_acceptedDrop.Rotation is { } rotation
            ? ReferenceEquals(rotation, drag.LocalTextRotation)
            : ReferenceEquals(move, drag.LocalTextMove) &&
                (_acceptedDrop.Transfer is null || ReferenceEquals(_acceptedDrop.Transfer, drag.TextTransfer)));

    private readonly record struct AcceptedDrop(DragSessionId Session, Control? Target, DragEffects Effect, bool Stock,
        PointF Position, TextMoveSource? Move, LocalTextRotation? Rotation, LocalTextTransfer? Transfer);
}
