using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

public partial class Window
{
    private Controls.TitleBar? _titleBar;
    private bool _clientChrome;
    private WindowCapabilities _chromeCapabilities;

    /// <summary>Requests SoloUI's themed title bar when the native window is created. False by default.</summary>
    /// <remarks>
    /// The backend or window manager can retain system decorations. Full-screen windows do not show the themed title bar.
    /// </remarks>
    public bool PreferClientDecorations { get; init; }

    private bool HasMergedClientCaption => _titleBar is { Content: not null } title && title.Content == _captionBand;
    private float DesiredChromeHeight => _titleBar is not { Visible: true } title ? 0
        : HasMergedClientCaption ? title.DesiredSize.Height : title.CaptionHeight;
    internal CaptionColors? MergedBreezeCaptionColors => HasMergedClientCaption && CaptionBackgroundGradient is null
        ? _titleBar?.BreezeColors : null;
    internal float CaptionCornerRadius => _titleBar is { Breeze: not null, LinuxCaption.RoundTopCorners: true } &&
        Host?.Configuration.State == WindowState.Normal ? 5 : 0;
    private float MergedCaptionFloor => _titleBar is { Breeze: not null } title ? title.CaptionHeight
        : EffectiveTheme.Metrics.TitleBarHeight * MergedCaptionMinimumScale;
    internal float ChromeTop { get; private set; }
    internal float MergedCaptionMinimumScale { get; init; } = 1f;

    private bool NeedsTitleBar => _clientChrome && CaptionContent is not SoloUI.Controls.TitleBar;
    internal bool HasClientChrome => _clientChrome;

    internal void ApplyChrome(in SurfaceConfiguration configuration)
    {
        UpdateCaptionLayout(configuration.NativeCaption);
        var client = !configuration.SystemTitleBar && configuration.State != WindowState.FullScreen;
        var native = Host?.Surface;
        ClientCaption? caption = native?.ClientCaption;
        var capabilities = native?.Capabilities ?? default;
        bool gesturesChanged = capabilities.InteractiveMove != _chromeCapabilities.InteractiveMove ||
            capabilities.InteractiveResize != _chromeCapabilities.InteractiveResize;
        _chromeCapabilities = capabilities;
        if (client == _clientChrome)
        {
            if (caption is { } linux && _titleBar is { } title)
            {
                bool shapeChanged = title.LinuxCaption?.RoundTopCorners != linux.RoundTopCorners;
                title.UpdateLinuxCaption(linux, configuration.State == WindowState.Maximized);
                if (shapeChanged) { title.Invalidate(Affects.Paint); }
            }
            if (client && gesturesChanged) { OwnSurface.Router.RequestHoverRefresh(); }
            return;
        }

        _clientChrome = client;
        if (NeedsTitleBar)
        {
            bool merge = (MergeClientCaption || caption.HasValue) && _captionBand is not null;
            var title = new Controls.TitleBar(caption)
            {
                BackgroundGradient = merge ? CaptionBackgroundGradient : null,
                ReservedDragWidth = merge ? _captionDragWidth : 0,
            };
            if (caption is { } linux) { title.UpdateLinuxCaption(linux, configuration.State == WindowState.Maximized); }
            _titleBar = title;
            AddPart(title, above: true);
            if (title.ReservedDragWidth > 0 && _captionBand is { } band)
            {
                var failures = RemoveChildCapturing(band);
                failures.Capture((Title: title, Band: band), static state => state.Title.Content = state.Band);
                Invalidate(Affects.Measure | Affects.Paint);
                failures.ThrowIfAny();
            }
        }
        else if (_titleBar is { } old)
        {
            _titleBar = null;
            var failures = default(CleanupFailures);
            if (old.Content is { } band && band == _captionBand)
            {
                failures.Add(old.RemoveChildCapturing(band));
                failures.Capture((Window: this, Band: band), static state => state.Window.AddPart(state.Band, above: true));
            }
            failures.Add(RemoveChildCapturing(old));
            failures.Add(old.DisposeCapturing());
            Invalidate(Affects.Measure | Affects.Paint);
            failures.ThrowIfAny();
        }

        Invalidate(Affects.Measure | Affects.Paint);
    }

    internal Edges ResizeEdgesAt(PointF point)
    {
        if (!_clientChrome || !_chromeCapabilities.InteractiveResize || State != WindowState.Normal || !LocalBounds.Contains(point))
        {
            return Edges.None;
        }

        const float edge = 4;
        const float corner = 8;
        var width = LocalBounds.Width;
        var height = LocalBounds.Height;
        var horizontal = point.X < MathF.Min(corner, width / 2) ? Edges.Left :
            point.X >= width - MathF.Min(corner, width / 2) ? Edges.Right : Edges.None;
        var vertical = point.Y < MathF.Min(corner, height / 2) ? Edges.Top :
            point.Y >= height - MathF.Min(corner, height / 2) ? Edges.Bottom : Edges.None;
        if (horizontal != Edges.None && vertical != Edges.None)
        {
            return horizontal | vertical;
        }

        if (point.X < edge || point.X >= width - edge)
        {
            return horizontal;
        }

        return point.Y < edge || point.Y >= height - edge ? vertical : Edges.None;
    }

    internal Result<PlatformException> BeginInteractiveMove(Control source, PointerEventArgs args) =>
        OwnSurface.Router.RequestWindowMove(source, args);

    internal Result<PlatformException> ShowSystemMenu(Control source, PointerEventArgs args) =>
        OwnSurface.Router.RequestWindowMenu(source, args);

    internal Result<PlatformException> ToggleAllDesktops() =>
        !IsModalBlocked && Host is { IsRetiring: false, Surface: { } native }
            ? native.ToggleAllDesktops()
            : new(new PlatformException("The window cannot change desktops in its current showing."));
}
