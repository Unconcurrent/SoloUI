using System.Drawing;

namespace SoloUI.Controls;

public partial class Toolbar
{
    /// <inheritdoc/>
    protected override SizeF MeasureCore(SizeF available) => MeasureToolbar(available);

    internal SizeF MeasureToolbar(SizeF available, Func<Control, SizeF, SizeF>? project = null,
        Func<Control, SizeF>? projectedDesired = null)
    {
        var metrics = EffectiveTheme.Metrics;
        var room = new SizeF(float.PositiveInfinity, metrics.ToolbarHeight);
        float width = Padding.Horizontal;
        int count = 0;
        foreach (var child in _controls)
        {
            if (child.Visible && child is not Spacer)
            {
                width += MeasureItem(child, room, project).Width;
                count++;
            }
        }

        _ = MeasureItem(_overflow, room, project);
        float gap = metrics.SpacingUnit;
        float offeredWidth = available.Width;
        if (float.IsFinite(offeredWidth))
        {
            float scale = Surface?.Scale ?? 1f;
            offeredWidth = LayoutRounding.LogicalEdge(LayoutRounding.PhysicalEdge(offeredWidth, scale), scale);
        }
        return new SizeF(width + (Math.Max(0, count - 1) * gap), ReadRowHeight(offeredWidth, metrics, projectedDesired));
    }

    private static SizeF MeasureItem(Control child, SizeF room, Func<Control, SizeF, SizeF>? project) =>
        project is null ? child.Measure(room) : project(child, room);

    internal override bool HasWidthDependentHeight => true;

    internal override float HeightForArrangedWidth(float width, float measuredHeight) => HeightForToolbarWidth(width);

    internal float HeightForToolbarWidth(float width, Func<Control, SizeF>? projectedDesired = null) =>
        ProjectedDesiredSize(new SizeF(width, ReadRowHeight(width, EffectiveTheme.Metrics, projectedDesired))).Height;

    private float ReadRowHeight(float width, ThemeMetrics metrics, Func<Control, SizeF>? desired)
    {
        float lane = Math.Max(0, width - Padding.Horizontal);
        float gap = metrics.SpacingUnit;
        return WrapRows(ReadRowFit(lane, gap, desired), lane, gap, metrics.ToolbarHeight, new(desired)) * metrics.ToolbarHeight;
    }

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size) => ArrangeToolbar(size);

    internal void ArrangeToolbar(SizeF size, Action<Control, RectangleF>? arrange = null, Func<Control, SizeF>? desired = null)
    {
        var metrics = EffectiveTheme.Metrics;
        float gap = metrics.SpacingUnit;
        float width = Math.Max(0, size.Width - Padding.Horizontal);
        var fit = ReadRowFit(width, gap, desired);
        var pass = new ToolbarArrange(desired, arrange, size.Height);
        int rows = WrapRows(fit, width, gap, metrics.ToolbarHeight, pass);
        float firstHeight = rows > 1 ? Math.Min(size.Height, metrics.ToolbarHeight) : size.Height;
        ArrangeFirstRow(fit, width, gap, firstHeight, pass);
    }

    private void ArrangeFirstRow(RowFit fit, float width, float gap, float height, ToolbarArrange pass)
    {
        var (cut, reserved, excess, _) = fit;
        var project = pass.Arrange;

        int overflowIndex = 0;
        bool overflowChanged = false;
        float x = Padding.Left;
        int spacers = 0;
        for (int index = 0; index < cut; index++)
        {
            if (_controls[index] is Spacer { Visible: true }) { spacers++; }
        }

        for (int index = 0; index < _controls.Count; index++)
        {
            var child = _controls[index];
            if (index >= cut && Wraps(child)) { continue; }
            bool presented = child.Visible && index < cut && !EdgeSeparator(index, cut);
            if (presented)
            {
                if (child is Spacer)
                {
                    PlaceToolbarItem(child, RectangleF.Empty, shown: true, project);
                    x += excess / spacers;
                }
                else
                {
                    var desired = Desired(child, pass.Desired);
                    PlaceToolbarItem(child, ItemSlot(desired, x, desired.Width, height), shown: true, project);
                    x += desired.Width + gap;
                }
            }
            else
            {
                PlaceToolbarItem(child, RectangleF.Empty, shown: false, project);
                if (child is ButtonBase action && child.Visible && index >= cut)
                {
                    if (project is null) { overflowChanged |= RecordOverflowAction(action, overflowIndex); }
                    overflowIndex++;
                }
            }
        }

        if (project is not null)
        {
            var slot = overflowIndex > 0 ? ItemSlot(Desired(_overflow, pass.Desired), Padding.Left + width - reserved, reserved, height)
                : RectangleF.Empty;
            project(_overflow, slot);
            return;
        }

        if (overflowIndex < _overflowed.Count)
        {
            _overflowed.RemoveRange(overflowIndex, _overflowed.Count - overflowIndex);
            overflowChanged = true;
        }
        if (overflowChanged)
        {
            _menu?.Close();
        }

        _overflow.SetPresentationHidden(overflowIndex == 0);
        if (overflowIndex == 0)
        {
            _overflow.ArrangeExact(RectangleF.Empty);
        }
        else
        {
            ArrangeItem(_overflow, Padding.Left + width - reserved, reserved, height);
        }
    }

    private bool RecordOverflowAction(ButtonBase action, int index)
    {
        if (index == _overflowed.Count) { _overflowed.Add(action); return true; }
        if (_overflowed[index] == action) { return false; }
        _overflowed[index] = action;
        return true;
    }

    private void PlaceToolbarItem(Control child, RectangleF slot, bool shown, Action<Control, RectangleF>? project)
    {
        if (project is not null) { project(child, slot); return; }
        if (!shown) { child.SetPresentationHidden(true); }
        child.ArrangeExact(slot);
        if (shown) { child.SetPresentationHidden(Wraps(child) && !HasRowPixels(child)); }
    }

    private RowFit ReadRowFit(float width, float gap, Func<Control, SizeF>? desired = null)
    {
        int cut = FindCut(width, gap, desired);
        float reserved = 0, row = width;
        bool overflow = HasOverflowedActions(cut);
        if (overflow)
        {
            reserved = Math.Min(width, Desired(_overflow, desired).Width);
            row = Math.Max(0, width - reserved - gap);
            cut = FindCut(row, gap, desired);
        }
        return new(cut, reserved, Math.Max(0, row - RowWidth(cut, gap, desired)), overflow || HasItem(0, cut));
    }

    private bool HasOverflowedActions(int cut)
    {
        for (int index = cut; index < _controls.Count; index++)
        {
            if (_controls[index] is ButtonBase { Visible: true }) { return true; }
        }
        return false;
    }

    private static bool Wraps(Control child) => child.Visible && child is not (ButtonBase or Separator or Spacer);

    // Measure and arrange use the same row breaks. The controls retain their toolbar membership throughout resizing.
    private int WrapRows(RowFit fit, float width, float gap, float rowHeight, ToolbarArrange pass)
    {
        int rows = fit.HasPrimaryRow ? 1 : 0;
        float used = 0;
        bool started = false;
        for (int index = fit.Cut; index < _controls.Count; index++)
        {
            var child = _controls[index];
            if (!Wraps(child)) { continue; }
            var desired = Desired(child, pass.Desired);
            float itemWidth = Math.Min(width, desired.Width);
            float start = used > 0 ? used + gap : 0;
            if (!started || start + itemWidth > width)
            {
                rows++;
                start = 0;
                started = true;
            }
            if (pass.Height is { } height)
            {
                float top = (rows - 1) * rowHeight;
                var slot = ItemSlot(desired, Padding.Left + start, itemWidth, Math.Clamp(height - top, 0, rowHeight));
                slot.Offset(0, top);
                PlaceToolbarItem(child, slot, shown: true, pass.Arrange);
            }
            used = start + itemWidth;
        }
        return Math.Max(1, rows);
    }

    private bool HasRowPixels(Control child) =>
        Rectangle.Intersect(PhysicalBounds, child.PhysicalBounds) is { Width: > 0, Height: > 0 };

    private readonly record struct RowFit(int Cut, float Reserved, float Excess, bool HasPrimaryRow);

    private readonly record struct ToolbarArrange(Func<Control, SizeF>? Desired, Action<Control, RectangleF>? Arrange = null,
        float? Height = null);

    private static SizeF Desired(Control control, Func<Control, SizeF>? project) => project?.Invoke(control) ?? control.DesiredSize;

    private int FindCut(float available, float gap, Func<Control, SizeF>? desired = null)
    {
        float used = 0;
        for (int index = 0; index < _controls.Count; index++)
        {
            var child = _controls[index];
            if (!child.Visible || child is Spacer || EdgeSeparator(index, _controls.Count))
            {
                continue;
            }

            used += Desired(child, desired).Width + (used > 0 ? gap : 0);
            if (used > available)
            {
                return index;
            }
        }

        return _controls.Count;
    }

    private float RowWidth(int end, float gap, Func<Control, SizeF>? desired = null)
    {
        float width = 0;
        int count = 0;
        for (int index = 0; index < end; index++)
        {
            var child = _controls[index];
            if (child.Visible && child is not Spacer && !EdgeSeparator(index, end))
            {
                width += Desired(child, desired).Width;
                count++;
            }
        }
        return width + (Math.Max(0, count - 1) * gap);
    }

    private bool EdgeSeparator(int index, int end)
    {
        if (_controls[index] is not Separator)
        {
            return false;
        }

        return !HasItem(0, index) || !HasItem(index + 1, end);
    }

    private bool HasItem(int start, int end)
    {
        for (int index = start; index < end; index++)
        {
            if (_controls[index] is { Visible: true } control && control is not (Separator or Spacer)) { return true; }
        }

        return false;
    }

    private static void ArrangeItem(Control child, float x, float width, float height) =>
        child.ArrangeExact(ItemSlot(child, x, width, height));

    private static RectangleF ItemSlot(Control child, float x, float width, float height) =>
        ItemSlot(child.DesiredSize, x, width, height);

    private static RectangleF ItemSlot(SizeF desired, float x, float width, float height)
    {
        float itemHeight = Math.Min(height, desired.Height);
        return new(x, (height - itemHeight) / 2, width, itemHeight);
    }

}
