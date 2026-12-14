using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Input;
using SoloUI.Platform;
using SoloUI.Visuals;

namespace SoloUI.Controls;

internal sealed partial class CaptionButton
{
    private static readonly Icon _menuIcon = Lucide.Get("menu");
    private static readonly Icon _pinIcon = Lucide.Get("pin");
    private static readonly Icon _pinnedIcon = Lucide.Get("circle-dot");

    protected override ValueTask OnPointerDown(PointerEventArgs e)
    {
        if (_kind != NativeCaptionButton.Menu || e.Handled || e.Button is not (PointerButton.Left or PointerButton.Right)
            || Window is not { } window
            || (e.Button == PointerButton.Left && window.ResizeEdgesAt(e.WindowPosition) != Edges.None))
        {
            return base.OnPointerDown(e);
        }

        // The compositor uses the seat serial of this press, not the eventual button activation.
        e.Handled = true;
        return Report(window.ShowSystemMenu(this, e));
    }

    private ValueTask Report(Result<PlatformException> request) =>
        !request.IsSuccess && Surface?.Host is { } host
            ? host.Application.ReportBuiltInFailureAsync(this, request.Error) : default;

    private void PaintLinuxCaption(in PaintContext context, RectangleF bounds, ClientCaption caption, Window? window)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) { return; }
        if (caption.Style.Breeze is { } breeze)
        {
            PaintBreezeCaption(in context, bounds, caption, breeze, window);
            return;
        }

        bool active = window?.IsActive == true;
        bool maximized = window?.State == WindowState.Maximized;
        bool pinned = caption.OnAllDesktops is true;
        bool engaged = context.State is VisualState.Hovered or VisualState.Pressed;
        var theme = context.Theme;
        Color ink = active || engaged ? theme.Foreground : theme.MutedForeground;
        Color plate = Color.Empty;
        if (_kind == NativeCaptionButton.Close && engaged)
        {
            plate = theme.StateColor(theme.Destructive, context.State);
            ink = theme.DestructiveForeground;
        }
        else if (caption.Style.Appearance == ClientCaptionAppearance.Gnome || engaged || _kind == NativeCaptionButton.AllDesktops && pinned)
        {
            plate = theme.StateColor(theme.Card, engaged ? context.State : VisualState.Hovered);
        }

        var icon = _kind switch
        {
            NativeCaptionButton.Menu => _menuIcon,
            NativeCaptionButton.AllDesktops => pinned ? _pinnedIcon : _pinIcon,
            NativeCaptionButton.Minimize => _minus,
            NativeCaptionButton.Maximize => maximized ? _restore : _maximize,
            _ => _close,
        };
        float circle = Math.Min(24, Math.Min(bounds.Width, bounds.Height));
        if (!plate.IsEmpty) { context.Canvas.FillEllipse(Centered(bounds, circle), plate); }
        var artwork = new ArtworkMark(icon, Centered(bounds, Math.Min(theme.Metrics.IconSize, circle * 0.72f)), ink);
        artwork.Paint(context.Canvas);
    }

    private static RectangleF Centered(RectangleF bounds, float size) =>
        new(bounds.X + ((bounds.Width - size) / 2), bounds.Y + ((bounds.Height - size) / 2), size, size);
}
