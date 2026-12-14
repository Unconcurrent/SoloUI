using System.Drawing;
using SoloUI.Platform;

namespace SoloUI.Text;

internal readonly record struct DescriptionText(TextSelectionMember Member, Edit? Editor, Control Scope,
    int Attachment, WindowHost Host, TextSource Source, long Revision)
{
    internal static string? ValueOf(ControlDescription description) => description.State.HasFlag(ControlDescriptionState.Password)
        ? null : description.Value ?? (description.Role == ControlRole.Text ? description.Name : null);

    internal static DescriptionText? Resolve(Control control, ControlDescription description)
    {
        if (description.Role is not (ControlRole.Edit or ControlRole.Text) ||
            ValueOf(description) is not { } value ||
            !description.State.HasFlag(ControlDescriptionState.Visible) || control.IsDisposingOrDisposed ||
            control.Surface is not { Host: { IsRetiring: false } host } surface ||
            control.CompositionIfAny is not { } composition) { return null; }

        Visuals.Text? part = null;
        Edit? editor = null;
        foreach (var entry in composition.Parts)
        {
            if (entry.Part is Visuals.Text { IsSelectionContent: true } text)
            {
                if (part is not null) { return null; }
                part = text;
            }
            if (entry.Part is Edit edit)
            {
                if (editor is not null) { return null; }
                editor = edit;
            }
        }
        if (part is null || (description.Role == ControlRole.Edit) != (editor is not null) ||
            editor is { Password: true } or { HasPreedit: true } ||
            editor is not null && editor.Presentation != part ||
            editor is null && part.Projection is not null) { return null; }

        var member = part.SelectionMember;
        var source = member.Source;
        if (!member.IsCopyable || source != part.Source || source.GetText() != value)
        { return null; }
        surface.TextSelection.RebuildOrder(surface.Root);
        if (!surface.TextSelection.Order.Contains(member) || member.Scope is not { } scope) { return null; }
        return new(member, editor, scope, control.Attachment, host, source, source.Revision);
    }

    private SurfaceTextSelection Owner => Host.Root.TextSelection;

    internal TextInputSelection Selection
    {
        get
        {
            if (Owner.GetMemberRange(Member) is { } positions)
            { return new(positions.Active.Offset, positions.Anchor.Offset); }
            var active = Owner.ActivePosition(Member);
            if (Owner.TryGetSlice(Member, out int start, out int count))
            {
                return active?.Offset == start ? new(start, start + count) : new(start + count, start);
            }
            int caret = active?.Offset ?? (Editor is null ? 0 : Member.LastCaret);
            return new(caret, caret);
        }
    }

    internal TextAffinity Affinity => Owner.ActivePosition(Member)?.Affinity ?? TextAffinity.Forward;

    internal TextInputRange Character(int index)
    {
        int start = Member.Align(index, TextAffinity.Backward);
        int end = index == Source.Length ? index : Member.Align(index + 1, TextAffinity.Forward);
        return new(start, end - start);
    }

    internal bool CanSelect
    {
        get
        {
            var control = Member.Control;
            if (control.IsDisposingOrDisposed || control.Surface?.Host != Host || !control.CanHoldFocus ||
                control.Window?.IsModalBlocked == true || Host.IsRetiring || Host.IsRouteSuspended ||
                Host.Root.Owner.ActiveDesignSurface is not null || !Host.Root.CanReceiveKeyboardAfterFocus(control)) { return false; }
            if (Host.Root.KeyboardRecipient?.CompositionIfAny is { } composition)
            {
                foreach (var entry in composition.Parts)
                {
                    if (entry.Part is Edit { HasPreedit: true }) { return false; }
                }
            }
            return true;
        }
    }

    private bool Owns(TextInputRange range) => Owner.GetMemberRange(Member) is { } current &&
        Math.Min(current.Anchor.Offset, current.Active.Offset) == range.Start &&
        Math.Max(current.Anchor.Offset, current.Active.Offset) == range.End;

    private bool Current(Func<bool>? admitted) => CanSelect && admitted?.Invoke() != false &&
        Resolve(Member.Control, Member.Control.Describe()) == this;

    internal bool Select(TextInputRange range, Func<bool>? admitted = null)
    {
        if (!Current(admitted) || (uint)range.Start > (uint)Source.Length ||
            (uint)range.Length > (uint)(Source.Length - range.Start) ||
            Member.Align(range.Start, TextAffinity.Backward) != range.Start ||
            Member.Align(range.End, TextAffinity.Forward) != range.End) { return false; }
        if (Owns(range)) { return true; }
        var control = Member.Control;
        if (!control.Focus() || !Current(admitted) || Host.Root.FocusedControl != control ||
            Host.Root.KeyboardRecipient != control) { return false; }
        if (Owns(range)) { return true; }
        if (Editor is not null) { return Editor.SelectRange(range.Start, range.Length); }
        Owner.Set(new(Member, range.Start, TextAffinity.Backward), new(Member, range.End, TextAffinity.Forward));
        return true;
    }

    internal int CaretLine => Member.Part.DescriptionLine(Selection.Caret, Affinity);
    internal int LineAt(int index) => Member.Part.DescriptionLine(index, TextAffinity.Forward);
    internal TextInputRange? Line(int index) => Member.Part.DescriptionLineRange(index);
    internal TextInputRange? Visible => Member.Part.DescriptionVisibleRange();
    internal RectangleF Bounds(TextInputRange range) =>
        Member.Part.DescriptionBounds(range, range.Start == Selection.Caret ? Affinity : TextAffinity.Forward);

    internal TextInputRange? Hit(PointF point) =>
        Member.Part.TryDescriptionHit(point, out int index) ? Character(index) : null;
}
