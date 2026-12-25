using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Platform;

namespace SoloUI;

public partial class Window
{
    private const float _captionDragWidth = 48;
    private CaptionBand? _captionBand;
    private CaptionIcon? _captionIcon;
    private NativeCaptionLayout _nativeCaption;
    private float _arrangedCaptionHeight;
    private int _hostedCaptionBottom;

    /// <summary>Gets or initializes the content for the window's caption band.</summary>
    /// <remarks>
    /// When the backend supports it, the band shares the title bar with the native window buttons and a reserved
    /// drag region. Otherwise the band sits at the top of the client area, below any title bar.
    /// </remarks>
    public Control? CaptionContent
    {
        get => _captionBand?.Slot.Content;
        init
        {
            VerifyMutable();
            if (_captionBand is { } existing)
            {
                existing.Slot.Set(value);
                return;
            }

            if (value is null) { return; }
            var band = new CaptionBand();
            band.Slot.Set(value);
            _captionBand = band;
            _captionIcon = new CaptionIcon(this);
            AddPart(band, above: true);
            AddPart(_captionIcon, above: true);
        }
    }

    /// <summary>Gets or initializes a brush for the window's application-owned caption band.</summary>
    /// <remarks>On supported Windows frames, the brush continues behind the hosted window buttons.</remarks>
    public RelativeLinearGradient? CaptionBackgroundGradient { get; init; }

    internal SizeF NativeCaptionMinimumSize { get; init; }
    internal WindowLaunchIdentity? LaunchIdentity { get; init; }
    internal string? MacWindowCycleGroup { get; init; }
    internal bool MergeClientCaption { get; init; }
    internal Func<SizeF, float, float, float>? ResolveCaptionHeight { get; init; }

    private void UpdateCaptionLayout(in NativeCaptionLayout layout)
    {
        if (layout == _nativeCaption) { return; }
        var previous = _nativeCaption;
        _nativeCaption = layout;
        var old = previous.Buttons.WithBandBottom(_hostedCaptionBottom);
        var next = layout.Buttons.WithBandBottom(_hostedCaptionBottom);
        if ((previous with { Buttons = default }) == (layout with { Buttons = default }) &&
            old.Minimize == next.Minimize && old.Maximize == next.Maximize && old.Close == next.Close)
        {
            OwnSurface.AddDamage(old.Bounds(old.Hovered));
            OwnSurface.AddDamage(old.Bounds(old.Pressed));
            OwnSurface.AddDamage(next.Bounds(next.Hovered));
            OwnSurface.AddDamage(next.Bounds(next.Pressed));
            return;
        }
        Invalidate(Affects.Measure | Affects.Paint);
    }

    private Thickness CaptionInsets => _nativeCaption.VisibleInsets;
    private float CaptionIconWidth => _nativeCaption.Height > 0 && !_nativeCaption.HideIcon && Icon is not null ? 30 : 0;
    private float CaptionReserve => _nativeCaption.Height <= 0 ? 0 :
        _nativeCaption.Leading + CaptionIconWidth + _nativeCaption.Trailing + _captionDragWidth;

    private SizeF MeasureCaption(SizeF available)
    {
        if (_captionBand is not { } band || HasMergedClientCaption) { return SizeF.Empty; }
        var offer = new SizeF(Math.Max(0, available.Width - CaptionReserve), available.Height);
        var measured = band.Measure(offer);
        return new(measured.Width + CaptionReserve,
            _nativeCaption.FixedHeight ? _nativeCaption.Height : Math.Max(measured.Height, _nativeCaption.Height));
    }

    private float ResolveArrangedCaptionHeight(SizeF available, float desired, float floor) =>
        Math.Min(available.Height, Math.Max(floor, ResolveCaptionHeight?.Invoke(available, desired, floor) ?? desired));

    private void PaintCaptionFace(in PaintContext context, bool fill)
    {
        if (_arrangedCaptionHeight <= 0) { return; }
        var insets = CaptionInsets;
        var visible = insets.Inset(LocalBounds.Size);
        float paintWidth = visible.Width + Math.Min(_nativeCaption.RightPaintOutset, insets.Right);
        var bounds = new RectangleF(insets.Left, insets.Top + ChromeTop, paintWidth, _arrangedCaptionHeight);
        if (CaptionBackgroundGradient is { } gradient && context.Canvas.ExportTarget is null)
        {
            context.Canvas.FillRectangle(bounds, gradient.Resolve(bounds));
            PaintHostedCaptionButtons(in context, bounds);
            SoloUI.Controls.TabStrip.PaintStripRule(context.Canvas, bounds, context.Theme);
        }
        else if (fill || CaptionBackgroundGradient is not null)
        {
            SoloUI.Controls.TabStrip.PaintStripFace(context.Canvas, bounds, context.Theme);
        }
        else { SoloUI.Controls.TabStrip.PaintStripRule(context.Canvas, bounds, context.Theme); }
    }

    private void PaintHostedCaptionButtons(in PaintContext context, RectangleF caption)
    {
        var buttons = _nativeCaption.Buttons.WithBandBottom(_hostedCaptionBottom);
        if (!buttons.Visible) { return; }
        using var clip = context.Canvas.Clip(caption);
        PaintHostedCaptionButton(in context, buttons, NativeCaptionButton.Minimize);
        PaintHostedCaptionButton(in context, buttons, NativeCaptionButton.Maximize);
        PaintHostedCaptionButton(in context, buttons, NativeCaptionButton.Close);
    }

    private void PaintHostedCaptionButton(in PaintContext context, NativeCaptionButtons buttons, NativeCaptionButton button)
    {
        var pixels = buttons.Bounds(button);
        float scale = context.Canvas.Scale;
        var bounds = new RectangleF(pixels.X / scale, pixels.Y / scale, pixels.Width / scale, pixels.Height / scale);
        var state = buttons.Hovered == button
            ? buttons.Pressed == button ? VisualState.Pressed : VisualState.Hovered : VisualState.Default;
        var (face, artwork) = SoloUI.Controls.CaptionButton.PrepareCaption(bounds, button, context.Theme, state,
            State == WindowState.Maximized, hosted: true);
        face.Paint(context.Canvas);
        artwork.Paint(context.Canvas);
    }

    private float ArrangeCaption(SizeF available, float x, float y)
    {
        if (_captionBand is not { } band || HasMergedClientCaption) { return 0; }
        float desired = band.DesiredSize.Height;
        float height = _nativeCaption.FixedHeight && ResolveCaptionHeight is null
            ? Math.Min(available.Height, _nativeCaption.Height)
            : ResolveArrangedCaptionHeight(available, desired, _nativeCaption.Height);

        float first = Math.Min(available.Width, _nativeCaption.Leading + CaptionIconWidth);
        float iconStart = Math.Min(first, _nativeCaption.Leading);
        var systemIcon = new RectangleF(x + iconStart, y, first - iconStart, height);
        _captionIcon?.ArrangeExact(systemIcon);
        float trailing = Math.Max(first, available.Width - _nativeCaption.Trailing);
        float width = Math.Max(0, available.Width - CaptionReserve);
        band.ArrangeExact(new(x + first, y, width, height));

        var drag = _nativeCaption.Height > 0
            ? new RectangleF(x + first + width, y, trailing - first - width, height)
            : RectangleF.Empty;
        var blank = RectangleF.Empty;
        if (_nativeCaption.Height > 0)
        {
            blank = band.BlankCaptionBounds;
            blank.Offset(band.Bounds.Location);
        }
        _hostedCaptionBottom = LayoutRounding.PhysicalEdge(y + height, OwnSurface.Scale);
        Host?.Surface?.SetCaptionRegions(Host.ToSystem(drag), Host.ToSystem(blank), Host.ToSystem(systemIcon));
        return height;
    }

    private sealed class CaptionIcon(Window owner) : Control
    {
        protected override void OnPaint(in PaintContext context)
        {
            if (owner.Icon is not { } icon) { return; }
            var bounds = LocalBounds;
            float extent = Math.Min(context.Theme.Metrics.IconSize, Math.Min(bounds.Width, bounds.Height));
            if (extent > 0)
            {
                context.Canvas.DrawIcon(icon, new((bounds.Width - extent) / 2, (bounds.Height - extent) / 2, extent, extent),
                    context.Theme.Foreground);
            }
        }
    }

    private sealed class CaptionBand : Control, ICaptionDragContent
    {
        internal CaptionBand() => Slot = new(this);
        internal Controls.ContentSlot<Control> Slot { get; }

        public bool UsesWindowCaptionFace => Slot.Content is ICaptionDragContent { UsesWindowCaptionFace: true };

        public RectangleF BlankCaptionBounds
        {
            get
            {
                if (Slot.Content is not ICaptionDragContent content) { return RectangleF.Empty; }
                var bounds = content.BlankCaptionBounds;
                bounds.Offset(Slot.Content.Bounds.Location);
                return bounds;
            }
        }

        protected override SizeF MeasureCore(SizeF available) => Slot.Content?.Measure(available) ?? SizeF.Empty;

        protected override void ArrangeCore(SizeF size) => Slot.Content?.ArrangeExact(new(PointF.Empty, size));
    }
}

internal interface ICaptionDragContent
{
    RectangleF BlankCaptionBounds { get; }
    bool UsesWindowCaptionFace { get; }
}
