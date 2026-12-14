using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Terminal;

internal sealed class TerminalDockChrome : Control
{
    private const float _gap = 4;
    private const float _returnWidth = 152;
    private const float _locatedReturnWidth = 184;
    private readonly SplitButton _newTab;
    private readonly TerminalMoveButton _return;
    private readonly Button _hidden;

    internal TerminalDockChrome(TerminalWindow owner, SplitButton newTab, Button hidden)
    {
        _newTab = newTab;
        _return = new(owner);
        _hidden = hidden;
        AddPart(newTab, above: false);
        AddPart(hidden, above: false);
        AddPart(_return, above: false);
    }

    internal Control ReturnButton => _return;

    internal void SetTarget(TerminalDockSplit? dock, string? location = null, bool choose = false) =>
        _return.SetTarget(dock, dock is null ? "" : DockLabel(dock, location), location, choose);

    internal void SetPane(TerminalView? pane) =>
        _return.SetTarget(pane, pane is null ? "" : pane.SessionTitle ?? pane.LaunchTitle ?? "Terminal");

    internal static string DockLabel(TerminalDockSplit dock, string? location)
    {
        string title = TabTitle(dock);
        return location is null ? title : $"{location} · {title}";
    }

    private static string TabTitle(TerminalDockSplit dock) => dock.Header?.Text is { Length: > 0 } title ? title : "Tab";

    protected override SizeF MeasureCore(SizeF available)
    {
        var actions = _newTab.Measure(available);
        if (_hidden.Visible)
        {
            var hidden = _hidden.Measure(available);
            actions = new(actions.Width + hidden.Width + _gap, Math.Max(actions.Height, hidden.Height));
        }
        if (!_return.Visible) return actions;
        // Share the existing caption and leave room for the tab headers and their overflow control.
        float free = available.Width - actions.Width;
        float tabHeight = EffectiveTheme.Metrics.TabHeight;
        float reserve = Math.Clamp(free - 136, 32, Math.Max(80, 2 * tabHeight));
        // Reserve the extra space for a location, while leaving the optional title to ellipsis.
        float limit = Math.Clamp(free - reserve - _gap, 0, _return.HasLocation ? _locatedReturnWidth : _returnWidth);
        float width = Math.Min(limit, _return.Measure(new SizeF(limit, available.Height)).Width);
        return new(actions.Width + _gap + width, actions.Height);
    }

    protected override void ArrangeCore(SizeF size)
    {
        float width = Math.Min(size.Width, _newTab.DesiredSize.Width);
        _newTab.ArrangeExact(new RectangleF(0, 0, width, size.Height));
        if (_hidden.Visible)
        {
            float hiddenWidth = Math.Min(Math.Max(0, size.Width - width - _gap), _hidden.DesiredSize.Width);
            _hidden.ArrangeExact(new RectangleF(width + _gap, 0, hiddenWidth, size.Height));
            width += hiddenWidth + _gap;
        }
        if (!_return.Visible) return;
        float start = Math.Min(size.Width, width + _gap);
        _return.ArrangeExact(new RectangleF(start, 2, size.Width - start, Math.Max(0, size.Height - 4)));
    }

}
