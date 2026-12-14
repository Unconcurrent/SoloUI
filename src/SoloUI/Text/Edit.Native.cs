using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI.Text;

public sealed partial class Edit
{
    private sealed class NativeInput(Edit editor) : TextInputPart
    {
        private readonly ControlPart[] _dependencies = [editor];
        private char[] _preedit = [];
        private int _length;
        private int _cursorStart;
        private int _cursorEnd;

        protected override IReadOnlyList<ControlPart> Dependencies => _dependencies;

        internal ReadOnlySpan<char> Preedit => _preedit.AsSpan(0, _length);
        internal int PreeditCaret => _cursorStart;

        internal override void StartContext() => editor.InputContextChanged?.Invoke(true);

        internal override bool AcceptsTextInput => !editor.ReadOnly || editor.ReadOnlyCommitText is not null;

        internal void Synchronize(bool restart, TextInputDeliverySequence? cause = null) => RefreshTextInput(restart, cause);

        protected override TextInputRequest GetTextInputRequest()
        {
            if (editor.ReadOnly && editor.ReadOnlyCommitText is not null)
            {
                return new(editor.Owner?.LocalBounds ?? RectangleF.Empty, string.Empty, 0, 0, IsPassword: false);
            }

            if (!editor.TryTarget(out Target target)) { return new(default, "", 0, 0, editor.Password); }
            Range range = RangeOf(target);
            RectangleF caret = editor._text.InputCaretBounds(range.Active, range.Affinity);
            if (editor.Password) { return new(caret, "", 0, 0, true); }
            TextInputSelection selection = new(range.Active, range.Anchor);
            if (range.Length > 4000)
            {
                return new(caret, "", 0, 0, false) { BorrowedStart = range.Start, DocumentSelection = selection };
            }

            using var committed = editor.Document.Read();
            int before = Math.Max(0, range.Start - ((4000 - range.Length) / 2));
            int after = (int)Math.Min(committed.Length, (long)before + 4000);
            if (before != 0 && char.IsLowSurrogate(editor.Document.At(before))) { before++; }
            if (after < committed.Length && char.IsLowSurrogate(editor.Document.At(after))) { after--; }
            return new(caret, "", range.Active - before, range.Anchor - before, false)
            {
                BorrowedSource = editor.Document,
                BorrowedStart = before,
                BorrowedLength = after - before,
                DocumentSelection = selection,
            };
        }

        internal override bool TryGetInputBounds(TextInputRange requested, ReadOnlySpan<char> marked,
            out TextInputRange covered, out RectangleF bounds)
        {
            covered = default;
            bounds = default;
            return !editor.Password && marked.SequenceEqual(Preedit) && editor._text.TryGetInputBounds(requested, out covered, out bounds);
        }

        internal override bool TryGetInputIndex(PointF point, ReadOnlySpan<char> marked, out int index)
        {
            index = default;
            return !editor.Password && marked.SequenceEqual(Preedit) && editor._text.TryGetInputIndex(point, out index);
        }

        protected override void ApplyTextInput(in TextInputEdit edit) => _ = ApplyEdit(edit, null);

        internal override bool ApplySequenced(in TextInputEdit edit, TextInputDeliverySequence sequence) =>
            ApplyEdit(edit, sequence);

        private bool ApplyEdit(in TextInputEdit edit, TextInputDeliverySequence? delivery)
        {
            if (editor.ReadOnly)
            {
                if (!edit.Committed.IsEmpty)
                {
                    _ = editor.ReadOnlyCommitText?.Invoke(edit.Committed, delivery);
                }
                return true;
            }
            if (!editor.TryTarget(out Target target)) { return false; }
            if (edit.Replacement is { } requested && !CanApplyExactReplacement(requested, edit.Committed)) { return false; }
            Range range = RangeOf(target);
            bool changesRange = edit.Replacement.HasValue || edit.DeleteBefore != 0 || edit.DeleteAfter != 0;
            bool commits = !edit.Committed.IsEmpty || changesRange;
            bool hadPreedit = _length != 0;
            SetPreedit(edit.Composition, edit.CompositionCursorStart, edit.CompositionCursorEnd);
            if (!commits)
            {
                NotifyCompositionCancelled(hadPreedit);
                return true;
            }

            if (!changesRange && edit.Composition.IsEmpty
                && editor.CommitText is { } commit && commit(edit.Committed, delivery)) { return true; }
            if (delivery?.Retired == true) { return false; }

            if (edit.Replacement is { } exact)
            {
                editor.Replace(target, new(exact.Range.Start, exact.Range.End, TextAffinity.Forward),
                    edit.Committed, grouped: false, delivery, exact.CaretInInsertion);
                return true;
            }
            return ApplyOrdinaryReplacement(target, range, edit, hadPreedit || !edit.Composition.IsEmpty || changesRange, delivery);
        }

        private bool ApplyOrdinaryReplacement(Target target, Range range, in TextInputEdit edit, bool separate,
            TextInputDeliverySequence? delivery)
        {
            int start = target.Member.Align(Math.Max(0, range.Start - edit.DeleteBefore), TextAffinity.Backward);
            int end = target.Member.Align((int)Math.Min(editor.Document.Length, (long)range.Start + range.Length + edit.DeleteAfter),
                TextAffinity.Forward);
            var replacement = new Range(start, end, TextAffinity.Forward);
            if (!separate && editor.CompleteInsertion is { } complete)
            {
                EnsureRange(target, delivery);
                if (delivery?.Retired == true) { return false; }
                if (complete(start, end, edit.Committed) is { } completion)
                {
                    var text = string.Concat(edit.Committed, completion.Suffix);
                    var group = new TextEditGroup(target.Member.Identity, editor._group);
                    editor.ApplyReplacement(target, replacement, text, group, delivery, caretInInsertion: null,
                        completion.Committed, anchor: start + edit.Committed.Length, selectionOwner: completion.Selection);
                    return true;
                }
            }
            editor.Replace(target, replacement, edit.Committed, grouped: !separate, delivery);
            return true;
        }

        private bool CanApplyExactReplacement(TextInputReplacement replacement, ReadOnlySpan<char> inserted)
        {
            var range = replacement.Range;
            using var read = editor.Document.Read();
            bool Splits(int index) => index > 0 && index < editor.Document.Length &&
                char.IsSurrogatePair(editor.Document.At(index - 1), editor.Document.At(index));
            return (uint)range.Start <= (uint)read.Length && (uint)range.Length <= (uint)(read.Length - range.Start) &&
                (uint)replacement.CaretInInsertion <= (uint)inserted.Length &&
                !Splits(range.Start) && !Splits(range.End) &&
                !SplitsSurrogate(inserted, replacement.CaretInInsertion);
        }

        private static bool SplitsSurrogate(ReadOnlySpan<char> text, int index) => index > 0 && index < text.Length &&
            char.IsHighSurrogate(text[index - 1]) && char.IsLowSurrogate(text[index]);

        protected override void OnInputContextEnded()
        {
            editor.BreakGroup();
            bool hadPreedit = _length != 0;
            EndPreedit();
            editor.InputContextChanged?.Invoke(false);
            NotifyCompositionCancelled(hadPreedit);
            editor.Owner?.Invalidate(Affects.Paint);
        }

        private void NotifyCompositionCancelled(bool hadPreedit)
        {
            if (hadPreedit && _length == 0) { editor.CompositionCancelled?.Invoke(); }
        }

        internal void EndPreedit() => SetPreedit([], 0, 0);

        private void SetPreedit(ReadOnlySpan<char> text, int cursorStart, int cursorEnd)
        {
            if (text.SequenceEqual(_preedit.AsSpan(0, _length)) && cursorStart == _cursorStart && cursorEnd == _cursorEnd) { return; }
            bool started = _length == 0 && !text.IsEmpty;
            if (_preedit.Length < text.Length) { Array.Resize(ref _preedit, Math.Max(text.Length, Math.Max(32, _preedit.Length * 2))); }
            text.CopyTo(_preedit);
            _length = text.Length;
            _cursorStart = cursorStart;
            _cursorEnd = cursorEnd;
            if (started) { editor.CompositionStarted?.Invoke(); }
            editor.RefreshProjection();
        }
    }
}
