using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Export;

internal readonly record struct PdfFlowSlice(int Top, int Bottom)
{
    internal int Height => Bottom - Top;
}

internal readonly record struct PdfFlowPage(PdfFlowSlice Body, PdfFlowSlice Header);

internal static class PdfFlowPlanner
{
    private readonly record struct Fragment(PdfFlowSlice Slice, PdfFlowSlice Header, Control Owner,
        bool BreakBefore, bool KeepWithNext);

    internal static List<PdfFlowPage> Plan(Control root, ExportFlowBlock[] blocks, WindowFrame frame,
        PdfGeometry geometry, CancellationToken cancellationToken)
    {
        List<Fragment> fragments = [];
        int previousBottom = 0;
        foreach (var block in blocks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (block?.Control is not { } control || !Contains(root, control) || !Enum.IsDefined(block.Breaks) ||
                (block.RepeatHeader && block.Breaks != ExportFlowBreaks.TableRows))
            {
                throw Invalid("Each flow block must belong to its document and declare a supported break mode.", block?.Control);
            }
            Rectangle bounds = control.PhysicalBounds;
            if (!control.IsVisibleInTree || bounds.Height == 0) { continue; }
            if (bounds.Top < previousBottom || bounds.Left < 0 || bounds.Right > geometry.Pixels.Width ||
                WindowFrame.ClipOf(control) != bounds)
            {
                throw Invalid("Flow blocks must be visible, unclipped and ordered without overlap.", control);
            }
            if (block.BreakBefore && fragments.Count > 0 && fragments[^1].KeepWithNext)
            {
                throw Invalid("A forced page break conflicts with the preceding keep-with-next.", control);
            }
            previousBottom = bounds.Bottom;
            AddFragments(fragments, block, frame, bounds);
        }

        if (fragments.Count == 0)
        {
            fragments.Add(new(new(0, root.PhysicalBounds.Bottom), default, root, false, false));
        }
        // Padding at the outside of the document is part of the first and last fragments.
        var first = fragments[0];
        var last = fragments[^1];
        fragments[0] = first with { Slice = first.Slice with { Top = 0 } };
        fragments[^1] = fragments[^1] with
        {
            Slice = fragments[^1].Slice with { Bottom = Math.Max(last.Slice.Bottom, root.PhysicalBounds.Bottom) }
        };
        return Paginate(fragments, geometry, cancellationToken);
    }

    private static void AddFragments(List<Fragment> fragments, ExportFlowBlock block, WindowFrame frame, Rectangle bounds)
    {
        if (block.Breaks == ExportFlowBreaks.TableRows)
        {
            AddTableRows(fragments, block, bounds);
            return;
        }
        List<int> cuts = [];
        if (block.Breaks == ExportFlowBreaks.ParagraphLines)
        {
            if (!frame.CollectPdfLineBreaks(block.Control, cuts))
            {
                throw Invalid("Paragraph breaks require one visible, untrimmed text visual with settled lines.", block.Control);
            }
        }

        if (block.KeepTogether) { cuts.Clear(); }
        int top = bounds.Top;
        bool first = true;
        foreach (int cut in cuts)
        {
            if (cut <= top || cut >= bounds.Bottom) { continue; }
            fragments.Add(new(new(top, cut), default, block.Control, first && block.BreakBefore, false));
            first = false;
            top = cut;
        }
        fragments.Add(new(new(top, bounds.Bottom), default, block.Control, first && block.BreakBefore, block.KeepWithNext));
    }

    private static void AddTableRows(List<Fragment> fragments, ExportFlowBlock block, Rectangle bounds)
    {
        if (block.Control is not StackPanel { Orientation: Orientation.Vertical } stack)
        {
            throw Invalid("Table breaks require a vertical StackPanel of fully realized rows.", block.Control);
        }
        int previousBottom = bounds.Top;
        List<PdfFlowSlice> rows = [];
        foreach (var row in stack.Controls)
        {
            if (!row.IsVisibleInTree || row.PhysicalBounds.Height == 0) { continue; }
            Rectangle rowBounds = row.PhysicalBounds;
            if (rowBounds.Top < previousBottom || WindowFrame.ClipOf(row) != rowBounds)
            {
                throw Invalid("Every realized table row must be visible, unclipped and in layout order.", row);
            }
            rows.Add(new(rowBounds.Top, rowBounds.Bottom));
            previousBottom = rowBounds.Bottom;
        }

        if (block.KeepTogether || rows.Count < 2)
        {
            fragments.Add(new(new(bounds.Top, bounds.Bottom), default, block.Control, block.BreakBefore, block.KeepWithNext));
            return;
        }

        int firstRow = block.RepeatHeader ? 1 : 0;
        PdfFlowSlice header = block.RepeatHeader ? new(bounds.Top, rows[firstRow].Top) : default;
        for (int i = firstRow; i < rows.Count; i++)
        {
            bool first = i == firstRow;
            bool last = i == rows.Count - 1;
            var slice = new PdfFlowSlice(first ? bounds.Top : rows[i].Top, last ? bounds.Bottom : rows[i].Bottom);
            fragments.Add(new(slice, first ? default : header, block.Control, first && block.BreakBefore, last && block.KeepWithNext));
        }
    }

    private static List<PdfFlowPage> Paginate(List<Fragment> fragments, PdfGeometry geometry, CancellationToken cancellationToken)
    {
        List<PdfFlowPage> pages = [];
        for (int start = 0; start < fragments.Count;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Fragment first = fragments[start];
            int lastFitting = start - 1;
            int end = start;
            long required = 0;
            for (; end < fragments.Count; end++)
            {
                var fragment = fragments[end];
                if (end > start && fragment.BreakBefore) { break; }
                required = (long)fragment.Slice.Bottom - first.Slice.Top + first.Header.Height;
                if (required > geometry.Pixels.Height) { break; }
                if (!fragment.KeepWithNext || end == fragments.Count - 1) { lastFitting = end; }
            }
            if (lastFitting < start)
            {
                while (end < fragments.Count - 1 && fragments[end].KeepWithNext) { end++; }
                required = (long)fragments[end].Slice.Bottom - first.Slice.Top + first.Header.Height;
                float needed = required / geometry.PixelsPerDip;
                float available = geometry.LayoutSize.Height;
                string size = FormattableString.Invariant(
                    $"The required group needs {needed:0.##} logical units but the page has {available:0.##}.");
                throw new PdfExportException(PdfExportErrorKind.Overflow, size, pages.Count + 1, Name(first.Owner));
            }
            pages.Add(new(new(first.Slice.Top, fragments[lastFitting].Slice.Bottom), first.Header));
            start = lastFitting + 1;
        }
        return pages;
    }

    private static bool Contains(Control root, Control child)
    {
        for (Control? current = child; current is not null; current = current.Parent)
        {
            if (current == root) { return true; }
            if (current is ScrollView or ItemView) { return false; }
        }
        return false;
    }

    private static PdfExportException Invalid(string message, Control? control) =>
        new(PdfExportErrorKind.InvalidSource, message, controlName: control is null ? null : Name(control));

    internal static string Name(Control control) => string.IsNullOrEmpty(control.Name) ? control.GetType().Name : control.Name;
}
