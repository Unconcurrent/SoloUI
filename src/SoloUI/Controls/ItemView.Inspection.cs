using System.Drawing;

namespace SoloUI.Controls;

public abstract partial class ItemView
{
    private long _inspectorViewportRevision;
    internal readonly record struct InspectorRowIdentity(int Source, int Cache, long Viewport, int Geometry, int Translation);
    internal InspectorRowIdentity InspectorRealization => new(SourceRevision, _rowCacheVersion, _inspectorViewportRevision,
        Surface?.GeometryVersion ?? 0, Surface?.TranslationStamp ?? 0);
    internal ItemSource? InspectorSource => Source;
    internal double InspectorScroll => RenderedScroll;
    internal RectangleF InspectorRowBounds(int index) => RowBounds(index);
    internal bool InspectorRowVisible(int index) => RowArea.IntersectsWith(RowBounds(index));
}
