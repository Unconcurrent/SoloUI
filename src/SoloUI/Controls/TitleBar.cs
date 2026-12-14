// Design: TitleBar.
// Look: TitleBarHeight high, Card fill, 1 px Border line at the bottom. Window icon IconSize centred in a 30 square at
//   the start; title centred in the remaining width, SmallFont MutedForeground, ellipsis. Minimize, maximize or
//   restore and close columns at the end, each 46 wide with a centred IconSize Lucide icon (minus, square, copy for restore,
//   x) at the bundled Lucide 1.75 logical stroke. The Linux client bar uses desktop placement and, on Breeze,
//   a caption-wide desktop palette with its corresponding button shapes and spacing.
// Feel: Minimize and maximize hover with the Card hover mix and press with the pressed mix. Close hovers to
//   Destructive fill with DestructiveForeground icon. Buttons never take focus.
// Behaviour: Only where the system draws no title bar. Dragging the empty area moves the window, double click
//   maximizes or restores, right click opens the system window menu where the platform offers it. Resize edges of 4
//   around the window and 8 corner squares set the matching resize cursors.

using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Input;
using SoloUI.Platform;
using SoloUI.Text;
using SoloUI.Visuals;

namespace SoloUI.Controls;

/// <summary>The themed client title bar used where the desktop supplies no system title bar.</summary>
public partial class TitleBar : Control, IDragCandidate
{
    internal const float CaptionButtonWidth = 46;
    private readonly CaptionButton _minimize;
    private readonly CaptionButton _maximize;
    private readonly CaptionButton _close;
    private readonly ContentSlot<Control> _content;
    private int _refusedGesture;

    internal Window? PreviewWindow { get; init; }
    internal Window? CaptionWindow => PreviewWindow ?? Window;
    internal float ReservedDragWidth { get; init; }
    internal RelativeLinearGradient? BackgroundGradient { get; init; }

    /// <inheritdoc/>
    protected override void OnPaintBackground(in PaintContext context) => PaintCaptionBackground(context, LocalBounds);

    private void PaintCaptionBackground(in PaintContext context, RectangleF bounds)
    {
        if (BackgroundGradient is { } gradient && context.Canvas.ExportTarget is null)
        {
            context.Canvas.FillRectangle(bounds, gradient.Resolve(bounds));
        }
        else if (Breeze is { } breeze && BreezeColors is { } colors)
        {
            if (breeze.Gradient && CaptionWindow?.IsActive == true && context.Canvas.ExportTarget is null)
            {
                context.Canvas.FillRectangle(bounds, new LinearGradient(new(0, 0), new(0, bounds.Height * 0.8f),
                    BreezeCaption.AdjustValue(colors.Background, 1.2f), colors.Background));
            }
            else { context.Canvas.FillRectangle(bounds, colors.Background); }
        }
        else { PaintFrameBackground(context, bounds); }
    }

    internal bool AdmitsTouchMove(PointF windowPoint)
    {
        var local = new PointF(windowPoint.X - WindowOrigin.X, windowPoint.Y - WindowOrigin.Y);
        return AdmitsCaptionPoint(local);
    }

    private bool AdmitsCaptionPoint(PointF local)
    {
        if (PreviewWindow is not null || !LocalBounds.Contains(local) ||
            IsCaptionButtonHit(local)) { return false; }
        if (Content is not { } content || !content.Bounds.Contains(local)) { return true; }
        return content is ICaptionDragContent blank &&
            blank.BlankCaptionBounds.Contains(local.X - content.Bounds.X, local.Y - content.Bounds.Y);
    }

    private bool CanMove => Surface?.Host?.Surface?.Capabilities.InteractiveMove == true;

    /// <inheritdoc/>
    protected override Cursor? CursorAt(PointF localPoint) =>
        Cursor ?? (!Breeze.HasValue && CanMove && AdmitsCaptionPoint(localPoint) ? Input.Cursor.Grab : null);

    /// <summary>Gets the immutable design table for application-owned caption content.</summary>
    public static new DesignTable<TitleBar> DesignInfo { get; } =
        DesignTable.Extend<TitleBar>(Control.DesignInfo, static () => new TitleBar())
            .Slot(nameof(Content), static bar => bar.Content, static (bar, value) => bar.Content = value)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Creates a caption with private minimize, maximize/restore and close buttons.</summary>
    public TitleBar() : this(null) { }

    internal TitleBar(ClientCaption? caption)
    {
        _content = new(this);
        _minimize = new(NativeCaptionButton.Minimize);
        _maximize = new(NativeCaptionButton.Maximize);
        _close = new(NativeCaptionButton.Close);
        SelectionBoundary = TextSelectionBoundary.Disabled;
        Composition.Add(new CaptionFace(this), CompositionLayer.Background);
        Composition.Add(new CaptionPart(this), CompositionLayer.Content);
        Composition.Add(new PreparedFills(ResolveBottomRule), CompositionLayer.Overlay);
        AddPart(_minimize, above: true);
        AddPart(_maximize, above: true);
        AddPart(_close, above: true);
        if (caption is { } client) { InitializeLinuxCaption(client); }
    }

    /// <summary>Gets or sets optional live content replacing the caption text, while native caption buttons remain private.</summary>
    public Control? Content
    {
        get => _content.Content;
        set => _content.Set(value);
    }

    /// <summary>Uses the current small font unless an explicit font is inherited.</summary>
    protected override Font? DefaultFont(Theme theme) => theme.SmallFont;

    /// <summary>Uses Card for the title band.</summary>
    protected override Color DefaultBackColor(Theme theme) => theme.Card;

    /// <summary>Uses MutedForeground for the caption.</summary>
    protected override Color DefaultForeColor(Theme theme) => theme.MutedForeground;

    /// <summary>Measures the caption band and any editable custom content.</summary>
    protected override SizeF MeasureCore(SizeF available) => MeasureCaption(available, static (child, offer) => child.Measure(offer));

    internal bool CanProjectCaption => GetType() == typeof(TitleBar) &&
        CompositionIfAny?.Parts is [{ Part: CaptionFace }, { Part: CaptionPart }, { Part: PreparedFills }];

    internal SizeF MeasureCaption(SizeF available, Func<Control, SizeF, SizeF> measure)
    {
        var geometry = CaptionGeometry(float.PositiveInfinity);
        float fixedWidth = geometry.Start + geometry.Trailing + ReservedDragWidth;
        SizeF child = Content is { } content ? measure(content, new(Math.Max(0, available.Width - fixedWidth),
            ReservedDragWidth > 0 ? available.Height : CaptionHeight)) : SizeF.Empty;
        return new(child.Width + fixedWidth, Math.Max(CaptionHeight, child.Height));
    }

    /// <summary>Places private caption controls at the end and live content in the remaining band.</summary>
    protected override void ArrangeCore(SizeF size)
    {
        var slot = ArrangeCaption(size, static (button, bounds) => button.ArrangeExact(bounds));
        Content?.ArrangeAligned(slot, Alignment.Stretch, Alignment.Stretch);
    }

    internal RectangleF ArrangeCaption(SizeF size, Action<Control, RectangleF> arrange)
    {
        var geometry = CaptionGeometry(size.Width);
        ArrangeCaptionButtons(geometry.ButtonWidth, geometry.Trailing, geometry.Gap, geometry.Margin, size, arrange);
        var contentWidth = Math.Max(0, size.Width - geometry.Start - geometry.Trailing - ReservedDragWidth);
        return new(geometry.Start, 0, contentWidth, size.Height);
    }

    internal void PaintCaptionResize(in PaintContext context, RectangleF bounds)
    {
        PaintCaptionBackground(context, bounds);
        CaptionPart.PrepareIcon(this, bounds, context.Theme).Paint(context.Canvas);
        if (Content is not null || CaptionWindow is not { } window || context.Canvas.Text is not { } renderer) { return; }
        var text = CaptionPart.TitleBounds(this, bounds);
        if (text.Width == 0) { return; }
        var options = renderer.ShortcutOptions(context.Font, text.Width,
            trimming: TextTrimming.CharacterEllipsis, horizontalAlignment: Alignment.Center);
        using var caption = renderer.Prepare(window.Title, context.Font, options);
        renderer.DrawPrepared(context.Canvas, caption.Value, text,
            BreezeColors?.Foreground ?? context.StateTextColor(ForeColor), Alignment.Center);
    }

    internal void PaintCaptionRule(in PaintContext context, RectangleF bounds) => ResolveBottomRule(bounds, context).Paint(context.Canvas);

    private RectangleFills ResolveBottomRule(in RectangleF bounds, in PaintContext context)
    {
        float width = context.Theme.Metrics.BorderWidth;
        if (width <= 0) { return default; }
        float scale = context.Canvas.Scale;
        float height = Math.Min(bounds.Height, Math.Max(1, LayoutRounding.RoundPhysical(width * (double)scale)) / scale);
        var color = BreezeColors is { } colors ? Color.FromArgb(32, colors.Foreground) : context.Theme.Border;
        return new(new(new RectangleF(bounds.Left, bounds.Bottom - height, bounds.Width, height), color));
    }

    private sealed class CaptionFace(TitleBar bar) : VisualPart
    {
        public override SizeF Measure(SizeF available) => SizeF.Empty;
        public override void Arrange(RectangleF bounds) { }
        public override void Paint(in PaintContext context) => bar.OnPaintBackground(in context);
    }

    private sealed class CaptionPart(TitleBar bar) : VisualPart
    {
        private RectangleF _bounds;
        private RectangleF _titleBounds;
        private TextRenderer? _renderer;
        private TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Pin _caption;

        public override SizeF Measure(SizeF available) => SizeF.Empty;

        public override void Arrange(RectangleF bounds)
        {
            _bounds = bounds;
            _titleBounds = TitleBounds(bar, bounds);
        }

        internal static RectangleF TitleBounds(TitleBar bar, RectangleF bounds)
        {
            var geometry = bar.CaptionGeometry(bounds.Width);
            return new(bounds.X + geometry.Start, bounds.Y,
                Math.Max(0, bounds.Width - geometry.Start - geometry.Trailing), bounds.Height);
        }

        public override void Prepare(PreparationContext context)
        {
            ReleaseCaption();
            if (!context.IsPainting || bar.Content is not null || _titleBounds.Width == 0
                || bar.CaptionWindow is not { } window || context.TextRenderer is not { } renderer) { return; }
            var options = renderer.ShortcutOptions(context.Font, _titleBounds.Width,
                trimming: TextTrimming.CharacterEllipsis, horizontalAlignment: Alignment.Center);
            using var caption = renderer.Prepare(window.Title, context.Font, options);
            _caption = caption.Retain();
            _renderer = renderer;
        }

        public override void Paint(in PaintContext context)
        {
            try
            {
                PrepareIcon(bar, _bounds, context.Theme).Paint(context.Canvas);
                if (_renderer is { } renderer)
                {
                    renderer.DrawPrepared(context.Canvas, _caption.Value, _titleBounds,
                        bar.BreezeColors?.Foreground ?? context.StateTextColor(bar.ForeColor), Alignment.Center);
                }
            }
            finally { ReleaseCaption(); }
        }

        internal static ArtworkMark PrepareIcon(TitleBar bar, RectangleF bounds, Theme theme)
        {
            float reserve = bar.CaptionIconReserve;
            if (reserve == 0) { return default; }
            var geometry = bar.CaptionGeometry(bounds.Width);
            float extent = Math.Min(theme.Metrics.IconSize, reserve);
            RectangleF iconBounds = new(bounds.X + geometry.Leading + ((reserve - extent) / 2),
                bounds.Y + ((bounds.Height - extent) / 2), extent, extent);
            return new(bar.CaptionWindow?.Icon, iconBounds, bar.ForeColor);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { ReleaseCaption(); }
            base.Dispose(disposing);
        }

        private void ReleaseCaption()
        {
            _caption.Dispose();
            _renderer = null;
        }
    }

    /// <summary>Registers caption dragging, handles double clicks and requests the native menu from a right press.</summary>
    protected override ValueTask OnPointerDown(PointerEventArgs e)
    {
        if (e.Handled || Window is not { } window || Surface is not { Host: { } host } surface
            || !AdmitsCaptionPoint(e.GetPosition(this))) { return default; }
        if (e.Button == PointerButton.Right)
        {
            if (surface.Host.Surface?.Capabilities.SystemMenu != true) { return default; }
            e.Handled = true;
            var opened = window.ShowSystemMenu(this, e);
            return opened.IsSuccess ? default : host.Application.ReportBuiltInFailureAsync(this, opened.Error);
        }
        else if (e.Button == PointerButton.Left)
        {
            bool canMaximize = LinuxCaption?.Actions.HasFlag(ClientCaptionActions.Maximize) ?? true;
            if (canMaximize && e.ClickCount > 0 && e.ClickCount % 2 == 0)
            {
                window.State = window.State == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            }
            else
            {
                _refusedGesture = 0;
                if (!CanMove || !surface.Router.RegisterDragCandidate(this, e.Gesture)) { return default; }
            }
            e.Handled = true;
        }
        return default;
    }

    Control IDragCandidate.Owner => this;
    DragCandidateKind IDragCandidate.Kind => DragCandidateKind.Item;

    bool IDragCandidate.OfferMove(PointerEventArgs e)
    {
        if (_refusedGesture == e.Gesture || Window is not { } window || Surface?.Host is not { } host
            || (e.Buttons & PointerButtons.Left) == 0) { return false; }
        var moved = window.BeginInteractiveMove(this, e);
        if (moved.IsSuccess) { return true; }
        _refusedGesture = e.Gesture;
        host.Application.Boundary.Observe(host.Application.ReportBuiltInFailureAsync(this, moved.Error));
        return false;
    }

    void IDragCandidate.CandidateEnded() { }
}
