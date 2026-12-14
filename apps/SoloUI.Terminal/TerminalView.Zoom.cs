using System.Drawing;
using System.Globalization;
using SoloUI.Controls;
using Font = SoloUI.Text.Font;

namespace SoloUI.Terminal;

internal sealed partial class TerminalView
{
    private static readonly SizeF _zoomLabelSize = new(160, 64);
    private ZoomLabel? _zoomLabel;
    private UITimer? _zoomDismiss;

    protected override void ZoomFromTouch(int points) => ZoomWithFeedback(points);

    internal void ZoomWithFeedback(int delta)
    {
        float previous = CellHeight;
        Zoom(delta);
        if (CellHeight == previous) { return; }

        if (_zoomLabel is null)
        {
            _zoomLabel = new ZoomLabel
            {
                Name = "PaneZoom",
                Size = _zoomLabelSize,
                Focusable = false,
                TextSelectable = false,
                HorizontalTextAlignment = Alignment.Center,
                VerticalTextAlignment = Alignment.Center,
                Padding = Thickness.Zero,
            };
            AddPart(_zoomLabel, above: true);
            _zoomDismiss = new UITimer(this) { Interval = TimeSpan.FromMilliseconds(100) };
            _zoomDismiss.Tick += (_, _) =>
            {
                ClearZoomLabel();
                return default;
            };
        }

        float ratio = CellHeight / (_profile.FontSize * 1.35f);
        _zoomLabel.Text = ratio.ToString("P0", CultureInfo.CurrentCulture);
        ArrangeZoomLabel(LocalBounds.Size);
        _zoomDismiss!.Stop();
        _zoomDismiss.Start();
    }

    private void ArrangeZoomLabel(SizeF size)
    {
        var width = Math.Min(size.Width, _zoomLabelSize.Width);
        var height = Math.Min(size.Height, _zoomLabelSize.Height);
        _zoomLabel?.ArrangeExact(new RectangleF((size.Width - width) / 2, (size.Height - height) / 2, width, height));
    }

    private void ClearZoomLabel()
    {
        _zoomDismiss?.Stop();
        if (_zoomLabel is { IsDisposingOrDisposed: false } label) { label.Text = string.Empty; }
    }

    private sealed class ZoomLabel : Label
    {
        internal override bool IsHitTarget => false;

        protected override Font DefaultFont(Theme theme) => new(theme.Font.Family, 44, weight: 700);
    }
}
