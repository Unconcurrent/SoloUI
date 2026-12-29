using System.Drawing;
using SoloUI.Text;

namespace SoloUI.Controls;

public sealed partial class CodeTextBox
{
    private IReadOnlyList<CodeDiagnostic> _issues = [];

    /// <summary>Gets the current insertion offset in UTF-16 units.</summary>
    public int CaretOffset => Editing.CaretOffset;

    /// <summary>Focuses and selects a problem from the current analysis.</summary>
    public bool GoToDiagnostic(CodeDiagnostic diagnostic)
    {
        VerifyMutable();
        return _issues.Contains(diagnostic) && diagnostic.Start >= 0 && diagnostic.Length >= 0 &&
            diagnostic.Start <= Document.Length - diagnostic.Length && Focus() &&
            Editing.SelectRange(diagnostic.Start, diagnostic.Length);
    }

    /// <summary>Selects the next problem in source order, wrapping at either end.</summary>
    public bool NavigateDiagnostic(bool previous = false)
    {
        VerifyMutable();
        if (_issues.Count == 0) return false;
        int start = Editing.Selection is { } selection ? Math.Min(selection.Anchor, selection.Caret) : CaretOffset;
        var ordered = _issues.OrderBy(item => item.Start);
        var target = previous ? ordered.LastOrDefault(item => item.Start < start) ?? ordered.Last()
            : ordered.FirstOrDefault(item => item.Start > start) ?? ordered.First();
        return GoToDiagnostic(target);
    }

    private sealed class CodeMarks(CodeTextBox editor) : VisualPart
    {
        private readonly List<(RectangleF Bounds, Color Ink)> _marks = [];
        private readonly List<(RectangleF Bounds, Color Ink)> _waves = [];
        private readonly List<(RectangleF Bounds, Color Ink)> _gutter = [];
        private (long Revision, int Caret) _last = (-1, -1);
        private (int First, int Last) _brackets;
        private CodeAnalysis? _analysis;

        public override SizeF Measure(SizeF available) => SizeF.Empty;
        public override void Arrange(RectangleF bounds) { }

        private RectangleF At(int offset) => editor.Entry.CaretBounds(offset, TextAffinity.Forward);

        public override void Prepare(PreparationContext context)
        {
            if (!context.IsPainting) return;
            _marks.Clear();
            _waves.Clear();
            _gutter.Clear();
            var view = editor.EntryBounds;
            if (editor.Editing.HasPreedit || !editor.Entry.TryHit(view.Location, out var hit, clamp: true)) return;
            var theme = context.Theme;
            string text = editor.Text;
            int caret = Math.Clamp(editor.CaretOffset, 0, text.Length);
            if (editor.HasKeyboardFocus)
            {
                var current = At(caret);
                _marks.Add((new(view.X, current.Y, view.Width, current.Height), Color.FromArgb(15, theme.Ring)));
                if (_last != (editor.Document.Revision, caret) || _analysis != editor.Analysis)
                {
                    _last = (editor.Document.Revision, caret);
                    _analysis = editor.Analysis;
                    _brackets = Match(text, caret);
                }
                if (_brackets.First >= 0)
                {
                    Highlight(_brackets.First, theme);
                    Highlight(_brackets.Last, theme);
                }
            }
            var lines = editor.Document.Lines;
            for (int row = lines.LineAt(hit.Index); row < lines.Count; row++)
            {
                int offset = lines[row];
                var line = At(offset);
                if (line.Top >= view.Bottom) break;
                for (int i = offset; i < text.Length && text[i] is ' ' or '\t'; i++)
                {
                    if ((i - offset) % _indent.Length != 0 && text[i] != '\t') continue;
                    var cell = At(i);
                    if (cell.X > view.Right) break;
                    _marks.Add((new(cell.X, cell.Y, 1, cell.Height), theme.Border));
                }
                AddProblems(row, offset, view, theme);
            }
        }

        private void AddProblems(int row, int offset, RectangleF view, Theme theme)
        {
            var lines = editor.Document.Lines;
            string text = editor.Text;
            foreach (var diagnostic in editor._issues)
            {
                int start = diagnostic.Start;
                if (start < offset || start > text.Length || (row + 1 < lines.Count && start >= lines[row + 1])) continue;
                var left = At(start);
                int end = start + Math.Clamp(diagnostic.Length, 0, text.Length - start);
                var right = At(end);
                var color = diagnostic.IsWarning ? theme.Warning : theme.Destructive;
                float x = Math.Max(left.X, view.Left);
                float last = right.Y > left.Y ? view.Right : Math.Min(view.Right, Math.Max(left.X + 6, right.X));
                if (last > x) _waves.Add((new(x, left.Bottom - 3, last - x, 3), color));
                if (editor.ShowLineNumbers) _gutter.Add((new(2, left.Y + 2, 4, left.Height - 4), color));
            }
        }

        private void Highlight(int index, Theme theme)
        {
            var rect = At(index);
            rect.Width = Math.Max(4, At(index + 1).X - rect.X);
            _marks.Add((rect, Color.FromArgb(72, theme.Ring)));
        }

        private (int, int) Match(string text, int caret)
        {
            const string pairs = "()[]{}";
            int pos = caret;
            if (pos == text.Length || !pairs.Contains(text[pos], StringComparison.Ordinal)) pos--;
            if (pos < 0 || pairs.IndexOf(text[pos], StringComparison.Ordinal) is not (>= 0 and var pair)) return (-1, -1);
            if (InsideToken(pos)) return (-1, -1);
            int step = pair % 2 == 0 ? 1 : -1;
            int depth = 1;
            for (int i = pos + step; (uint)i < text.Length && Math.Abs(i - pos) <= 32768; i += step)
            {
                if (text[i] != text[pos] && text[i] != pairs[pair ^ 1] || InsideToken(i)) continue;
                if (text[i] == text[pos]) depth++;
                else if (text[i] == pairs[pair ^ 1] && --depth == 0) return (pos, i);
            }
            return (-1, -1);
        }

        // Providers classify whole literals and comments. Ignore delimiters inside their spans.
        private bool InsideToken(int offset)
        {
            if (_analysis is not { Colors: var ranges }) return false;
            int left = 0, right = ranges.Count;
            while (left < right)
            {
                int mid = left + (right - left) / 2;
                var range = ranges[mid];
                if (offset < range.Start) right = mid;
                else if (offset >= range.Start + range.Length) left = mid + 1;
                else return range.Length > 1;
            }
            return false;
        }

        public override void Paint(in PaintContext context)
        {
            foreach (var mark in _gutter) context.Canvas.FillRectangle(mark.Bounds, mark.Ink);
            using var clip = context.Canvas.Clip(editor.EntryBounds);
            foreach (var mark in _marks) context.Canvas.FillRectangle(mark.Bounds, mark.Ink);
            foreach (var (area, color) in _waves)
            {
                for (float x = area.Left; x < area.Right; x += 4)
                {
                    context.Canvas.FillRectangle(new(x, area.Top, 2, 1.5f), color);
                    context.Canvas.FillRectangle(new(x + 2, area.Top + 1.5f, 2, 1.5f), color);
                }
            }
        }
    }
}
