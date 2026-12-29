using System.Drawing;
using System.Runtime.CompilerServices;

namespace SoloUI.Controls;

public partial class StackPanel
{
    internal bool CanProjectStack => GetType() == typeof(StackPanel) && !HasVisualComposition;

    internal interface IStackLayoutPass
    {
        SizeF Measure(Control child, SizeF available);
        SizeF DesiredSize(Control child);
        bool DependsOnWidth(Control child);
        float HeightForWidth(Control child, float x, float width, SizeF desired, Alignment? alignment);
        void Arrange(Control child, RectangleF slot, Alignment? horizontal, Alignment? vertical);
    }

    private readonly struct LiveStackLayout : IStackLayoutPass
    {
        public SizeF Measure(Control child, SizeF available) => child.Measure(available);
        public SizeF DesiredSize(Control child) => child.DesiredSize;
        public bool DependsOnWidth(Control child) => child.HasWidthDependentAutoHeight;
        public float HeightForWidth(Control child, float x, float width, SizeF desired, Alignment? alignment) =>
            child.HeightForAlignedWidth(x, width, desired, alignment);
        public void Arrange(Control child, RectangleF slot, Alignment? horizontal, Alignment? vertical)
        {
            if (child.Visible) { child.ArrangeAligned(slot, horizontal, vertical); }
            else { child.ArrangeExact(slot); }
        }
    }

    internal SizeF MeasureStack<T>(SizeF available, ref T pass, out bool widthDependent) where T : struct, IStackLayoutPass
    {
        var padding = Padding;
        var vertical = _orientation == Orientation.Vertical;
        var inner = padding.Inset(available);
        var room = ReadChildOffer(inner, vertical);
        double along = 0;
        float across = 0;
        var visible = 0;
        widthDependent = false;
        foreach (var child in PublicChildren)
        {
            if (!child.Visible)
            {
                pass.Measure(child, SizeF.Empty);
                continue;
            }

            var desired = pass.Measure(child, room);
            if (vertical && pass.DependsOnWidth(child))
            {
                widthDependent = true;
                desired.Height = pass.HeightForWidth(child, padding.Left, inner.Width, desired, _crossAlignment);
            }
            along += vertical ? desired.Height : desired.Width;
            across = MathF.Max(across, vertical ? desired.Width : desired.Height);
            visible++;
        }

        along += visible > 1 ? (double)EffectiveSpacing * (visible - 1) : 0;
        float length = (float)Math.Min(float.MaxValue, along);
        return vertical
            ? padding.Outset(new SizeF(across, length))
            : padding.Outset(new SizeF(length, across));
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal void ArrangeStack<T>(SizeF size, ref T pass) where T : struct, IStackLayoutPass
    {
        var padding = Padding;
        var vertical = _orientation == Orientation.Vertical;
        double position = vertical ? padding.Top : padding.Left;
        var inner = padding.Inset(size);
        var cross = vertical ? inner.Width : inner.Height;
        var first = true;
        foreach (var child in PublicChildren)
        {
            if (!child.Visible)
            {
                pass.Arrange(child, new RectangleF(padding.Left, padding.Top, 0, 0), null, null);
                continue;
            }

            position += first ? 0 : EffectiveSpacing;
            first = false;
            var desired = pass.DesiredSize(child);
            if (vertical) { desired.Height = pass.HeightForWidth(child, padding.Left, cross, desired, _crossAlignment); }
            var offset = (float)Math.Min(float.MaxValue, position);
            var slot = vertical
                ? new RectangleF(padding.Left, offset, cross, desired.Height)
                : new RectangleF(offset, padding.Top, desired.Width, cross);
            pass.Arrange(child, slot, vertical ? _crossAlignment : null, vertical ? null : _crossAlignment);
            position += vertical ? desired.Height : desired.Width;
        }
    }
}
