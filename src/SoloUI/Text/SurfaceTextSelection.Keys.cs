using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Text;

internal sealed partial class SurfaceTextSelection
{
    internal ValueTask KeyAsync(Control origin, bool isDown, KeyEventArgs args)
    {
        if (!isDown || args.Handled || origin.Surface is not { Host: { } host } surface
            || !ReferenceEquals(surface.FocusedControl, origin)) { return default; }

        if (args.NativeClipboard is { } clipboard)
        {
            if (args.Key == Key.C && HasCopyableSelection(origin))
            {
                clipboard.Claimed = true;
                args.Handled = true;
            }
            return default;
        }

        if (args.Modifiers == Shortcut.PrimaryModifier)
        {
            if (args.Key == Key.C && Observable(_range) is not null)
            {
                var pending = CopySelectionAsync(origin);
                if (pending.IsCompletedSuccessfully)
                {
                    var copied = pending.Result;
                    args.Handled = !copied.IsSuccess || copied.Value;
                    return ReportCopyFailureAsync(host, origin, copied);
                }

                args.Handled = true;
                return CompleteCopyAsync(host, origin, pending);
            }
            if (args.Key == Key.A && MemberFor(origin) is { } member)
            {
                args.Handled = SelectAll(member);
            }
        }
        else if (args.Modifiers == KeyModifiers.Shift && args.Key is Key.Left or Key.Right)
        {
            args.Handled = MoveActive(args.Key == Key.Right ? 1 : -1);
        }

        return default;
    }

    internal ValueTask<Result<bool, Exception>> CopySelectionAsync(Control origin)
    {
        if (origin.Surface is not { Host: { } host } surface || !ReferenceEquals(surface.FocusedControl, origin)
            || Observable(_range) is null)
        {
            return new(new Result<bool, Exception>(false));
        }

        string text = GetSelectedText();
        return text.Length == 0 ? new(new Result<bool, Exception>(false)) : OfferTextAsync(host, text);
    }

    private static async ValueTask<Result<bool, Exception>> OfferTextAsync(WindowHost host, string text)
    {
        var offered = await host.Application.Clipboard.SetTextAsync(text, host.Native).ConfigureAwait(false);
        return offered.IsSuccess ? new(true) : new(offered.Error);
    }

    private static async ValueTask CompleteCopyAsync(WindowHost host, Control origin, ValueTask<Result<bool, Exception>> pending)
        => await ReportCopyFailureAsync(host, origin, await pending);

    private static ValueTask ReportCopyFailureAsync(WindowHost host, Control origin, Result<bool, Exception> result)
        => !result.IsSuccess && result.Error is not OperationCanceledException
            ? host.Application.ReportBuiltInFailureAsync(origin, result.Error) : default;

    internal bool HasCopyableSelection(Control origin) => origin.Surface?.FocusedControl == origin
        && Observable(_range) is { } range && Copy(range, default) != 0;

    internal Control? ContextMenuSelectionOwner(Control hit, PointF? local)
    {
        if (Observable(_range) is null || hit.Surface is not { FocusedControl: { } owner } surface ||
            owner.GetCapability<ICopyTarget>() is null || !owner.CanTakeInput)
        {
            return null;
        }

        RebuildOrder(surface.Root);
        if (Observable(_range) is null) { return null; }
        if (owner == hit) { return owner; }
        if (hit.CompositionIfAny is { } composition)
        {
            foreach (var entry in composition.Parts)
            {
                if (entry.Part is Visuals.Text text && TryGetSlice(text.SelectionMember, out int start, out int length) &&
                    (local is null || text.ContainsInputRangeAt(local.Value, start, length)))
                {
                    return owner;
                }
            }
        }
        return null;
    }

    internal bool CanDeselectAllFor(Control origin) => SelectionForDeselect(origin) is not null;

    internal void DeselectAllFor(Control origin)
    {
        if (SelectionForDeselect(origin) is not { } range) { return; }
        if (range.Active.Member.PlacesCaretOnPress) { Set(range.Active, range.Active); }
        else { Clear(); }
    }

    private Endpoints? SelectionForDeselect(Control origin)
    {
        if (origin.Surface is not { } surface || surface.FocusedControl != origin || !origin.CanTakeInput) { return null; }
        RebuildOrder(surface.Root);
        return Observable(_range);
    }

    internal bool SelectAllFor(Control origin, SurfaceRoot surface)
    {
        if (surface.Host is not { Native: not null, IsRetiring: false } showing || !origin.CanHoldFocus) { return false; }
        RebuildOrder(surface.Root);
        if (MemberFor(origin) is not { Scope: { } scope } member) { return false; }

        if (surface.FocusedControl != origin)
        {
            int attachment = origin.Attachment;
            int expectedFocus = unchecked(surface.ContentFocusEpoch + 1);
            if (!origin.Focus() || origin.Attachment != attachment || origin.Surface != surface || surface.Host != showing
                || showing.IsRetiring || showing.Native is null || surface.ContentFocusEpoch != expectedFocus || !origin.CanHoldFocus)
            {
                return false;
            }
            // A focus callback can invalidate the reading order or the original member's scope.
            RebuildOrder(surface.Root);
        }

        return member.Scope == scope && SelectAll(member);
    }

    private TextSelectionMember? MemberFor(Control control)
    {
        if (_range is { } range && ReferenceEquals(control.Surface?.FocusedControl, control))
        {
            return range.Anchor.Member;
        }

        if (control.CompositionIfAny is { } composition)
        {
            foreach (var entry in composition.Parts)
            {
                if (entry.Part is Visuals.Text text && Order.Contains(text.SelectionMember)) { return text.SelectionMember; }
            }
        }
        return null;
    }

    private bool MoveActive(int direction)
    {
        if (_range is not { } range) { return false; }
        TextPosition old = range.Active;
        TextAffinity affinity = direction > 0 ? TextAffinity.Forward : TextAffinity.Backward;
        int offset = old.Offset + direction;
        if ((uint)offset <= (uint)old.Member.Source.Length)
        {
            return Extend(old with { Offset = offset, Affinity = affinity });
        }

        for (int index = old.Member.Index + direction; (uint)index < (uint)Order.Count; index += direction)
        {
            TextSelectionMember member = Order[index];
            if (ReferenceEquals(member.Scope, range.Scope))
            {
                return Extend(new(member, direction > 0 ? 0 : member.Source.Length, affinity));
            }
        }
        return true;
    }
}
