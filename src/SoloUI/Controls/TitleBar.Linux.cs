using System.Drawing;
using SoloUI.Platform;

namespace SoloUI.Controls;

public partial class TitleBar
{
    private readonly List<CaptionButton> _leftButtons = [];
    private readonly List<CaptionButton> _rightButtons = [];
    private CaptionButton? _menu;
    private CaptionButton? _pin;

    internal ClientCaption? LinuxCaption { get; private set; }
    internal BreezeCaption? Breeze => LinuxCaption?.Style.Breeze;
    internal CaptionColors? BreezeColors => Breeze?.Colors(CaptionWindow?.IsActive == true);

    internal float CaptionHeight => Breeze?.CaptionHeight ?? EffectiveTheme.Metrics.TitleBarHeight;

    private int LeadingCount => _leftButtons.Count;
    private int TrailingCount => LinuxCaption is null ? 3 : _rightButtons.Count;
    private float PreferredButtonWidth => Breeze?.ButtonSize ?? (LinuxCaption is null ? CaptionButtonWidth : 34);
    private float CaptionIconReserve => LinuxCaption is null || (_menu?.Visible != true && CaptionWindow?.Icon is not null) ? 30 : 0;
    private float ButtonSpacing => Breeze.HasValue ? BreezeCaption.ButtonGap : 0;
    private float ButtonMargin => Breeze.HasValue ? BreezeCaption.SideMargin : 0;

    private void InitializeLinuxCaption(ClientCaption caption)
    {
        _minimize.ToolTipText = "Minimize";
        _close.ToolTipText = "Close";
        var menu = new CaptionButton(NativeCaptionButton.Menu) { ToolTipText = "Window menu" };
        var pin = new CaptionButton(NativeCaptionButton.AllDesktops);
        _menu = menu;
        _pin = pin;
        AddPart(menu, above: true);
        AddPart(pin, above: true);
        UpdateLinuxCaption(caption, maximized: false);
    }

    internal void UpdateLinuxCaption(ClientCaption caption, bool maximized)
    {
        if (_menu is not { } menu || _pin is not { } pin) { return; }
        var previous = LinuxCaption;
        LinuxCaption = caption;
        _maximize.ToolTipText = maximized ? "Restore" : "Maximize";
        pin.ToolTipText = caption.OnAllDesktops is true ? "Move to current desktop" : "Keep on all desktops";
        if (previous == caption) { return; }
        if (previous is { } old && old.Style == caption.Style && old.Actions == caption.Actions &&
            old.OnAllDesktops.HasValue == caption.OnAllDesktops.HasValue)
        {
            pin.Invalidate(Affects.Paint);
            return;
        }

        _leftButtons.Clear();
        _rightButtons.Clear();
        AddButtons(caption.Style.Left, _leftButtons);
        AddButtons(caption.Style.Right, _rightButtons);
        // Keep the requested controls available even if a desktop layout omits some of them.
        AddButtons("MS", _leftButtons);
        int close = _rightButtons.IndexOf(_close);
        AddButtons("IA", _rightButtons, close);
        AddButtons("X", _rightButtons);
        SetVisibility(_minimize);
        SetVisibility(_maximize);
        SetVisibility(_close);
        SetVisibility(menu);
        SetVisibility(pin);
        Invalidate(Affects.Measure | Affects.Paint);
    }

    private void SetVisibility(CaptionButton button) =>
        button.Visible = _leftButtons.Contains(button) || _rightButtons.Contains(button);

    private void AddButtons(ReadOnlySpan<char> registrations, List<CaptionButton> buttons, int index = -1)
    {
        if (LinuxCaption is not { } caption) { return; }
        foreach (char code in registrations)
        {
            CaptionButton? button = code switch
            {
                'I' when caption.Actions.HasFlag(ClientCaptionActions.Minimize) => _minimize,
                'A' when caption.Actions.HasFlag(ClientCaptionActions.Maximize) => _maximize,
                'X' => _close,
                'M' when caption.Actions.HasFlag(ClientCaptionActions.Menu) => _menu,
                'S' when caption.OnAllDesktops.HasValue => _pin,
                _ => null,
            };
            if (button is not null && !_leftButtons.Contains(button) && !_rightButtons.Contains(button))
            {
                if (index < 0) { buttons.Add(button); }
                else { buttons.Insert(index++, button); }
            }
        }
    }

    private (float Leading, float Trailing, float Start, float ButtonWidth, float Gap, float Margin) CaptionGeometry(float width)
    {
        int count = LeadingCount + TrailingCount;
        float spacing = ButtonSpacing;
        float margin = ButtonMargin;
        float preferred = count * PreferredButtonWidth + GroupGaps(LeadingCount) + GroupGaps(TrailingCount);
        float fit = Math.Min(1, width / preferred);
        float buttonWidth = PreferredButtonWidth * fit;
        float leading = fit * (LeadingCount * PreferredButtonWidth + GroupGaps(LeadingCount));
        float trailing = fit * (TrailingCount * PreferredButtonWidth + GroupGaps(TrailingCount));
        return (leading, trailing, Math.Min(leading + CaptionIconReserve, width), buttonWidth, spacing * fit, margin * fit);

        float GroupGaps(int buttons) => buttons == 0 ? 0 : (2 * margin) + ((buttons - 1) * spacing);
    }

    private void ArrangeCaptionButtons(float width, float trailing, float gap, float margin, SizeF size,
        Action<Control, RectangleF> arrange)
    {
        if (LinuxCaption is null)
        {
            arrange(_close, new(size.Width - width, 0, width, size.Height));
            arrange(_maximize, new(size.Width - (2 * width), 0, width, size.Height));
            arrange(_minimize, new(size.Width - (3 * width), 0, width, size.Height));
            return;
        }

        ArrangeGroup(_leftButtons, margin, width, gap, size.Height, arrange);
        ArrangeGroup(_rightButtons, size.Width - trailing + margin, width, gap, size.Height, arrange);
    }

    private static void ArrangeGroup(List<CaptionButton> buttons, float start, float width, float gap, float height,
        Action<Control, RectangleF> arrange)
    {
        for (int index = 0; index < buttons.Count; index++)
        {
            arrange(buttons[index], new(start + (index * (width + gap)), 0, width, height));
        }
    }

    private bool IsCaptionButtonHit(PointF local) =>
        IsButtonHit(_minimize, local) || IsButtonHit(_maximize, local) || IsButtonHit(_close, local) ||
        IsButtonHit(_menu, local) || IsButtonHit(_pin, local);

    private static bool IsButtonHit(CaptionButton? button, PointF point) =>
        button is { Visible: true } && button.Bounds.Contains(point);
}
