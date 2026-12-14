namespace SoloUI.Controls;

public abstract partial class ItemView
{
    internal bool UsesStockDesignerViewport => GetType() == typeof(TreeView) || GetType() == typeof(TableView);

    internal bool UsesStockDesignerResizeViewport => UsesStockDesignerViewport || GetType() == typeof(ListView);

    internal System.Drawing.SizeF MeasureResizeViewport(System.Drawing.SizeF available) => MeasureCore(available);

    internal bool OwnsItemViewportBar(ScrollBar bar) => UsesStockDesignerViewport &&
        (ReferenceEquals(_vertical, bar) && bar.Orientation == Orientation.Vertical ||
         this is TableView table && table.OwnsHorizontalViewportBar(bar));

    internal double RenderedRowOffset => RenderedScroll;

    internal ViewportIdentity ReadViewportIdentity() =>
        new(Attachment, ParentRevision, SourceRevision, Source?.OrderVersion ?? 0,
            this is TableView table ? table.ColumnStructure : 0);

    internal readonly record struct ViewportIdentity(int Attachment, int ParentRevision, int SourceRevision, int Order, int Columns);
}
