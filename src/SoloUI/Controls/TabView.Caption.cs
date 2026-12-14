using System.Drawing;
using SoloUI.Input;
using SoloUI.Visuals;

namespace SoloUI.Controls;

public partial class TabView
{
    private sealed class CaptionTabHeader : Control, ICaptionDragContent
    {
        private readonly TabView _owner;

        internal CaptionTabHeader(TabView owner)
        {
            _owner = owner;
            AddPart(owner._strip, above: false);
            AddPart(owner._trailing, above: false);
        }

        public RectangleF BlankCaptionBounds
        {
            get
            {
                // The tab and trailing slots own their full allocations, including disabled controls and strip actions.
                float occupied = Math.Max(_owner._strip.Bounds.Right, _owner._trailing.Bounds.Right);
                return new(occupied, 0, Math.Max(0, LocalBounds.Width - occupied), LocalBounds.Height);
            }
        }

        public bool UsesWindowCaptionFace => _owner.UsesWindowCaptionFace;

        protected override SizeF MeasureCore(SizeF available) => _owner.MeasureHeader(available.Width);

        protected override void ArrangeCore(SizeF size)
        {
            float scale = Surface?.Scale ?? 1;
            float trailing = LayoutRounding.CeilingSize(_owner._trailing.DesiredSize.Width, scale);
            float room = Math.Max(0, size.Width - trailing);
            float demand = _owner._strip.ResizeHeaderWidth;
            float strip = Math.Min(room, LayoutRounding.CeilingSize(demand, scale));
            _owner._strip.ArrangeExact(new(0, 0, strip, size.Height));
            _owner._trailing.ArrangeExact(new(strip, 0, Math.Min(trailing, size.Width - strip), size.Height));
        }

        protected override ValueTask OnKeyDown(KeyEventArgs e) => _owner.OnKeyDown(e);
    }

    private sealed class TrailingBand : Control
    {
        private readonly TabView _owner;

        internal TrailingBand(TabView owner)
        {
            _owner = owner;
            Slot = new(this);
            Composition.Add(new Box
            {
                CornerRadius = 0,
                ThemeFill = theme => owner.UsesWindowCaptionFace ? Color.Empty : theme.Card,
            }, CompositionLayer.Background);
            Composition.Add(new Box
            {
                CornerRadius = 0,
                ThemeFill = theme => owner.UsesWindowCaptionFace ? Color.Empty : theme.Border,
                UseBottomBorderHeight = true,
            }, CompositionLayer.Background);
        }

        internal ContentSlot<Control> Slot { get; }
        internal override Control StructuralOwner => _owner;

        protected override SizeF MeasureCore(SizeF available) => Slot.Content?.Measure(available) ?? SizeF.Empty;

        protected override void ArrangeCore(SizeF size)
        {
            var bounds = new RectangleF(PointF.Empty, size);
            if (_owner.CaptionHeader is null)
            {
                Slot.Content?.ArrangeAligned(bounds, Alignment.Stretch, Alignment.Center);
            }
            else { Slot.Content?.ArrangeExact(bounds); }
        }
    }
}
