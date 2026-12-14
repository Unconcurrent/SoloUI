using System.Drawing;
using SoloUI.Text;
using SoloUI.Visuals;
using Font = SoloUI.Text.Font;

namespace SoloUI.Controls;

public partial class MenuItem
{
    /// <summary>Measures a menu row, or a menu bar title.</summary>
    /// <param name="available">The room offered.</param>
    /// <returns>The desired size.</returns>
    protected override SizeF MeasureCore(SizeF available)
    {
        var theme = EffectiveTheme;
        var metrics = theme.Metrics;
        var unbounded = new SizeF(float.PositiveInfinity, float.PositiveInfinity);
        var text = MeasureText(_display, unbounded).Width;

        if (Parent is MenuBar)
        {
            return new SizeF(BarTitleWidth(text, metrics), metrics.MenuBarHeight);
        }

        _endWidth = _submenu is not null
            ? _shortcutGap + metrics.SmallIconSize
            : _shortcut is not null ? _shortcutGap + MeasureText(_shortcutText, theme.SmallFont, unbounded).Width : 0;
        var width = MenuRowWidth(text, metrics, _endWidth);
        if (Parent is not Menu { WrapItemCaptions: true })
        {
            return new SizeF(width, metrics.MenuItemHeight);
        }
        float textRoom = MathF.Max(1, available.Width - MenuRowWidth(0, metrics, _endWidth));
        float height = MeasureText(_display, new SizeF(textRoom, float.PositiveInfinity), TextWrapping.Wrap).Height;
        return new SizeF(MathF.Min(width, available.Width), MathF.Max(metrics.MenuItemHeight, height + metrics.SpacingUnit));
    }

    private void PrepareCaption(ref PreparedPrimitives.Commands parts, RectangleF area, Font font, Color color, bool showAccess)
    {
        if (_display.Length > 0 && area.Width > 0)
        {
            parts.Text(area, color, _display, font, Alignment.Start, TextTrimming.CharacterEllipsis,
                showAccess ? _accessIndex : -1);
        }
    }
}
