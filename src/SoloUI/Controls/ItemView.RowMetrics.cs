namespace SoloUI.Controls;

public abstract partial class ItemView
{
    private float _arrangedRowHeight;
    private float _arrangedRowViewport;

    // Keep a visible focused record in place when a theme changes row metrics. An offscreen focus does not
    // pull the user's viewport back. Ordinary scrolling and viewport resizing retain their existing policies.
    private void PreserveRowMetricAnchor(float height, float viewport)
    {
        if (_arrangedRowHeight != height || _arrangedRowViewport != viewport) { _inspectorViewportRevision++; }
        if (_arrangedRowHeight > 0 && _arrangedRowHeight != height && _focused >= 0 && _focused < ItemCount)
        {
            double top = _focused * (double)_arrangedRowHeight - RenderedScroll;
            double bottom = top + _arrangedRowHeight;
            if (top >= 0 && bottom <= _arrangedRowViewport)
            {
                double anchor = Math.Clamp(bottom, Math.Min(height, viewport), viewport);
                _scroll.Set((_focused + 1d) * height - anchor, MaxScroll);
            }
        }
        _arrangedRowHeight = height;
        _arrangedRowViewport = viewport;
    }
}
