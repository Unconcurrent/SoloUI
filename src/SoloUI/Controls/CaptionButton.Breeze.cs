using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Platform;

namespace SoloUI.Controls;

internal sealed partial class CaptionButton
{
    private static readonly Icon _breezeClose = BreezeGlyph("M5.5 5.5l9 9m0-9l-9 9");
    private static readonly Icon _breezeMinimize = BreezeGlyph("M4.5 8l5.5 5.5 5.5-5.5");
    private static readonly Icon _breezeMaximize = BreezeGlyph("M4.5 12l5.5-5.5 5.5 5.5");
    private static readonly Icon _breezeRestore = BreezeGlyph("M4.5 10 10 4.5l5.5 5.5L10 15.5Z");
    private static readonly Icon _breezePin = Icon.FromSvg(
        """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 20 20">
          <path fill="currentColor" d="M6 9l7-7 4 4-7 7z"/>
          <path d="M5 8l7 7M11 9l-8 8" fill="none" stroke="currentColor" stroke-width="1.2" stroke-linecap="round"/>
        </svg>
        """).Value;
    private static readonly Icon _breezePinned = Icon.FromSvg(
        """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 20 20">
          <path fill="currentColor" fill-rule="evenodd" d="M10 3a7 7 0 1 0 0 14 7 7 0 0 0 0-14m0 5.5a1.5 1.5 0 1 0 0 3 1.5 1.5 0 0 0 0-3"/>
        </svg>
        """).Value;

    private static Icon BreezeGlyph(string path) => Icon.FromSvg(
        $"""
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 20 20">
          <path d="{path}" fill="none" stroke="currentColor" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>
        </svg>
        """).Value;

    private void PaintBreezeCaption(in PaintContext context, RectangleF bounds, ClientCaption caption,
        BreezeCaption breeze, Window? window)
    {
        float size = Math.Min(breeze.ButtonSize, Math.Min(bounds.Width, bounds.Height));
        bool active = window?.IsActive == true;
        var colors = breeze.Colors(active);
        if (_kind == NativeCaptionButton.Menu)
        {
            context.Canvas.DrawIcon(window?.Icon ?? _menuIcon, Centered(bounds, size * 0.88f), colors.Foreground);
            return;
        }

        bool outlined = _kind == NativeCaptionButton.Close && breeze.OutlineClose;
        var plate = _kind == NativeCaptionButton.Close
            ? ClosePlate(breeze.Warning, colors.Foreground, context.State, active, outlined)
            : context.State == VisualState.Hovered ? colors.Foreground
            : context.State == VisualState.Pressed ? Color.FromArgb(77, colors.Foreground) : Color.Empty;
        if (!plate.IsEmpty)
        {
            context.Canvas.FillEllipse(Centered(bounds, size * 0.9f), plate);
        }

        var icon = _kind switch
        {
            NativeCaptionButton.Minimize => _breezeMinimize,
            NativeCaptionButton.Maximize => window?.State == WindowState.Maximized ? _breezeRestore : _breezeMaximize,
            NativeCaptionButton.AllDesktops => caption.OnAllDesktops == true ? _breezePinned : _breezePin,
            _ => _breezeClose,
        };
        context.Canvas.DrawIcon(icon, Centered(bounds, size), plate.IsEmpty ? colors.Foreground : colors.Background);
    }

    private static Color ClosePlate(Color warning, Color ink, VisualState state, bool active, bool outlined) =>
        state switch
        {
            VisualState.Pressed => BreezeCaption.AdjustValue(warning, 2f / 3f),
            VisualState.Hovered => active ? BreezeCaption.AdjustValue(warning, 1.5f) : warning,
            _ when outlined => active ? warning : ink,
            _ => Color.Empty,
        };
}
