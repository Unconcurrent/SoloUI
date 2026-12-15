using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Input;
using SoloUI.Platform;
using SoloUI.Visuals;

namespace SoloUI.Controls;

internal sealed partial class CaptionButton : ButtonBase
{
    private readonly NativeCaptionButton _kind;
    private static readonly Icon _minus = Lucide.Get("minus");
    private static readonly Icon _maximize = Lucide.Get("square");
    private static readonly Icon _restore = Lucide.Get("copy");
    private static readonly Icon _close = Lucide.Get("x");

    internal CaptionButton(NativeCaptionButton kind)
    {
        _kind = kind;
        SelectionBoundary = TextSelectionBoundary.Disabled;
        Composition.Add(new CaptionVisual(this), CompositionLayer.Content);
        Focusable = false;
        TabStop = false;
    }

    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Name = _kind switch
        {
            NativeCaptionButton.Minimize => "Minimize",
            NativeCaptionButton.Maximize => Window?.State == WindowState.Maximized ? "Restore" : "Maximize",
            NativeCaptionButton.Close => "Close",
            _ => description.Name,
        };
    }

    private sealed class CaptionVisual(CaptionButton button) : VisualPart
    {
        private RectangleF _bounds;

        public override SizeF Measure(SizeF available) => SizeF.Empty;
        public override void Arrange(RectangleF bounds) => _bounds = bounds;

        public override void Paint(in PaintContext context) => button.PaintCaption(context, _bounds);
    }

    internal void PaintCaption(in PaintContext context, RectangleF bounds)
    {
        var title = Parent as TitleBar;
        var window = title?.CaptionWindow ?? Window;
        if (title?.LinuxCaption is { } caption)
        {
            PaintLinuxCaption(context, bounds, caption, window);
            return;
        }
        var (face, artwork) = PrepareCaption(bounds, _kind, context.Theme, context.State,
            window?.State == WindowState.Maximized, hosted: false);
        face.Paint(context.Canvas);
        artwork.Paint(context.Canvas);
    }

    internal static (RectangleFill Face, ArtworkMark Artwork) PrepareCaption(RectangleF bounds,
        NativeCaptionButton button, Theme theme, VisualState state, bool maximized, bool hosted)
    {
        bool close = button == NativeCaptionButton.Close;
        Color background = close && state == VisualState.Hovered ? theme.Destructive
            : hosted && state == VisualState.Default ? Color.Empty
            : theme.StateColor(close && state == VisualState.Pressed ? theme.Destructive : theme.Card, state);
        Color color = close && state is VisualState.Hovered or VisualState.Pressed
            ? theme.DestructiveForeground : theme.MutedForeground;
        Icon icon = button switch
        {
            NativeCaptionButton.Minimize => _minus,
            NativeCaptionButton.Maximize => maximized ? _restore : _maximize,
            _ => _close,
        };
        float size = theme.Metrics.IconSize;
        RectangleF box = new(bounds.X + ((bounds.Width - size) / 2), bounds.Y + ((bounds.Height - size) / 2), size, size);
        return (new(bounds, background), new(icon, box, theme.StateTextColor(color, state)));
    }

    protected override ValueTask OnClick(ActivationEventArgs e)
    {
        if (Window is not { } window) { return default; }
        if (_kind == NativeCaptionButton.AllDesktops)
        {
            return Report(window.ToggleAllDesktops());
        }
        if (_kind == NativeCaptionButton.Menu) { return default; }
        if (_kind == NativeCaptionButton.Minimize) { window.State = WindowState.Minimized; }
        else if (_kind == NativeCaptionButton.Maximize)
        {
            window.State = window.State == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
        else
        {
            ValueTask<bool> closed = window.CloseAsync();
            if (closed.IsCompletedSuccessfully) { _ = closed.Result; }
            else { return FinishClose(closed); }
        }
        return default;
    }

    private static async ValueTask FinishClose(ValueTask<bool> closed) => _ = await closed;
}
