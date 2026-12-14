using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI.Text;

internal sealed partial class TextSelectionGesture
{
    private HeldDrag? _hold;
    private UITimer? _holdTimer;

    internal void CancelHeldDrag()
    {
        _hold = null;
        _holdTimer?.Stop();
    }

    private HeldDrag? PrepareHold(SurfaceRoot surface, TextSelectionMember member, TextPosition click, PointerEventArgs args)
    {
        if (args.ClickCount != 1 || args.Modifiers != KeyModifiers.None || args.Buttons != PointerButtons.Left ||
            member.Control is not TextField { CanOfferTextDrag: true, HasKeyboardFocus: true } || !member.IsCopyable ||
            surface.Router.RoutedPointerHit(args) != member.Control || selection.Snapshot is not { } range ||
            selection.GetMemberRange(member) is not { } ends)
        {
            return null;
        }

        int start = Math.Min(ends.Anchor.Offset, ends.Active.Offset);
        int length = Math.Abs(ends.Anchor.Offset - ends.Active.Offset);
        var origin = surface.Router.CapturedPointerPress(args);
        return origin != InputOrigin.None && HitsSelection(member, args.WindowPosition, start, length)
            ? new(origin, click, range.Revision, surface.FocusEpoch, start, length) : null;
    }

    private static bool HitsSelection(TextSelectionMember member, PointF point, int start, int length)
        => VisibleBounds(member).Contains(point) && member.Part.ContainsInputRangeAt(ToLocal(member.Control, point), start, length);

    private void ArmHold(SurfaceRoot surface, HeldDrag hold, long pressedAt)
    {
        if (surface.Host is not { } host) { return; }
        _hold = hold;
        var app = host.Application;
        long now = app.Timestamp;
        var remaining = TimeSpan.FromMilliseconds(300) - app.Time.GetElapsedTime(Math.Min(pressedAt, now), now);
        if (remaining <= TimeSpan.Zero)
        {
            QueueHold();
            return;
        }

        var timer = _holdTimer ??= CreateHoldTimer(surface.Root);
        timer.Interval = remaining;
        timer.Start();
    }

    private UITimer CreateHoldTimer(Control owner)
    {
        var timer = new UITimer(owner);
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            QueueHold();
            return default;
        };
        return timer;
    }

    private void QueueHold()
    {
        if (_hold is not null && _press is { } press && press.Member.Control.Surface?.Host is { } host)
        {
            host.Input.Enqueue(new WindowInput { Kind = WindowInputKind.HeldTextDrag, HeldTextGesture = press.Gesture });
            // A timer fires after input is drained. Wake the next pass without bypassing queued input.
            host.Application.Wake();
        }
    }

    private bool IsCurrentHold(Press press, HeldDrag hold) => IsLive(press) && _hold == hold &&
        press.Member.Control is TextField { CanOfferTextDrag: true, HasKeyboardFocus: true, Surface: { } surface } &&
        surface.FocusEpoch == hold.FocusEpoch && selection.Snapshot?.Revision == hold.SelectionRevision;

    internal async ValueTask HoldElapsed(InputRouter router, int gesture, PointF point)
    {
        if (_press is not { } press || press.Gesture != gesture || _hold is not { } hold) { return; }
        var owner = press.Member.Control;
        if (!IsCurrentHold(press, hold) || router.HitTest(point) != owner ||
            !HitsSelection(press.Member, point, hold.Start, hold.Length) ||
            !router.TryClaimHeldTextDrag(press.Member, gesture, hold.Origin))
        {
            if (_press == press) { CancelHeldDrag(); }
            return;
        }

        if (!IsCurrentHold(press, hold) || owner.Surface?.Host is not { } host)
        {
            if (_press == press) { Reset(); }
            router.RemoveBehaviorDrag(press.Member);
            return;
        }

        string text;
        using (var read = press.Member.Source.Read()) { text = new string(read.Span.Slice(hold.Start, hold.Length)); }
        Reset();
        var result = await router.StartHeldTextDrag(press.Member, gesture, hold.Origin, hold.Start, text);
        if (!result.IsSuccess && owner.Surface?.Host == host && owner.Attachment == press.Attachment)
        {
            await host.Application.ReportBuiltInFailureAsync(owner, result.Error);
        }
    }

    private readonly record struct HeldDrag(InputOrigin Origin, TextPosition Click, long SelectionRevision, int FocusEpoch,
        int Start, int Length);
}
