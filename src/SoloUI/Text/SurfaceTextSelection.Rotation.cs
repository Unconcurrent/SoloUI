namespace SoloUI.Text;

internal sealed partial class SurfaceTextSelection
{
    private void ApplyRotation(Endpoints range, TextChange change, TextRotation rotation)
    {
        if (Observable(range) is null)
        {
            TextPosition caret = Transform(range.Active, change);
            SetRange(new(range.Scope, caret, caret));
            return;
        }

        (TextPosition start, TextPosition end) = Sorted(range);
        TextPosition mappedStart = start;
        TextPosition mappedEnd = end;
        bool touched = false;
        for (int index = start.Member.Index; index <= end.Member.Index; index++)
        {
            TextSelectionMember member = Order[index];
            if (!ReferenceEquals(member.Scope, range.Scope) || !ReferenceEquals(member.Source, change.Source)) { continue; }
            (int first, int length) = MemberSlice(member, start, end, member.Source.Length);
            int last = first + length;
            touched |= rotation.Touches(first, last);
            if (length != 0 && !rotation.TryMapRange(first, last, out first, out last))
            {
                CollapseRotation(range, change);
                return;
            }

            // Across members, a starting slice must still reach the end and an ending slice must still begin at zero.
            if ((member != start.Member && first != 0) || (member != end.Member && last != member.Source.Length))
            {
                CollapseRotation(range, change);
                return;
            }
            if (member == start.Member) { mappedStart = start with { Offset = first }; }
            if (member == end.Member) { mappedEnd = end with { Offset = last }; }
        }

        if (Align(mappedStart) != mappedStart || Align(mappedEnd) != mappedEnd)
        {
            CollapseRotation(range, change);
            return;
        }
        bool forward = range.Anchor == start;
        SetRange(forward ? new(range.Scope, mappedStart, mappedEnd) : new(range.Scope, mappedEnd, mappedStart), touched);
    }

    private void CollapseRotation(Endpoints range, TextChange change)
    {
        TextPosition caret = Transform(range.Active, change);
        SetRange(new(range.Scope, caret, caret));
    }
}
