using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

internal sealed partial class TabStrip
{
    private readonly Icon _overflowIcon = Lucide.Get("chevron-down");
    private Menu? _overflowMenu;
    private readonly List<(TabPage Page, MenuItem Item)> _overflowItems = [];
    private bool _hoverOverflow;
    private bool _menuAnchoredToOverflow;

    internal RectangleF OverflowBounds => OverflowSlot(LocalBounds.Size, HeadersWidth);
    private float HeadersWidth => _headerLaneWidth;

    private static float HeaderWidth(SizeF size, float total, float scale)
    {
        int width = LayoutRounding.PhysicalEdge(size.Width, scale);
        if (LayoutRounding.PhysicalEdge(total, scale) <= width) { return size.Width; }
        int overflow = Math.Min(LayoutRounding.PhysicalEdge(size.Height, scale), width / 2);
        return LayoutRounding.LogicalEdge(width - overflow, scale);
    }

    private static RectangleF OverflowSlot(SizeF size, float width) => new(width, 0, size.Width - width, size.Height);

    private void PaintOverflow(Canvas canvas, Theme theme, RectangleF slot, bool hovered, bool running)
    {
        if (slot.Width <= 0 || slot.Height <= 0) { return; }
        if (hovered)
        {
            canvas.FillRectangle(slot, CaptionHover(theme, VisualState.Hovered));
        }

        if (running)
        {
            canvas.FillRectangle(new(slot.X + 2, slot.Y + 1, Math.Max(0, slot.Width - 4), Math.Min(2, slot.Height)),
                theme.Warning);
        }

        var extent = Math.Min(theme.Metrics.SmallIconSize, Math.Min(slot.Width, slot.Height));
        var ink = OverflowInk(theme);
        if (_view.AdaptiveCaptionHeaders && HeadersWidth <= 0 && slot.Width >= _chooserTitleWidth + extent + 10)
        {
            canvas.DrawString("Tabs", Font, new(slot.X + 6, slot.Y, slot.Width - extent - 10, slot.Height), ink,
                Alignment.Start, Alignment.Center);
            canvas.DrawIcon(_overflowIcon, new(slot.Right - extent - 4, slot.Y + (slot.Height - extent) / 2, extent, extent), ink);
            return;
        }
        canvas.DrawIcon(_overflowIcon, new(slot.X + (slot.Width - extent) / 2,
            slot.Y + (slot.Height - extent) / 2, extent, extent), ink);
    }

    private void PaintKeyboardMark(Canvas canvas, Theme theme, float height, float offset, HeaderLayout headers,
        RectangleF overflow)
    {
        int selected = _view.SelectedIndex;
        if (!HasKeyboardFocus || (uint)selected >= (uint)headers.Count || _view.SelectedPage == _drag?.Page) return;

        var mark = KeyboardMark(headers.Bounds(selected, height, offset));
        if (mark.Width > 0 && mark.Left >= 0 && mark.Right <= headers.Lane)
        {
            canvas.FillRectangle(mark, HeaderInk(theme, selected: true));
        }
        else if (overflow.Width > 0)
        {
            canvas.FillRectangle(KeyboardMark(overflow), OverflowInk(theme));
        }
    }

    private Color OverflowInk(Theme theme) => _view.HeaderAppearance is null && _view.BreezeCaptionColors is { } colors
        ? colors.Foreground : theme.Foreground;

    private static RectangleF KeyboardMark(RectangleF owner) =>
        CenteredCaptionMarker(owner, Math.Max(owner.Top, owner.Bottom - 4), Math.Min(1, owner.Height));

    private bool HasHiddenRunningTab(HeaderLayout headers, float offset)
    {
        // A partly clipped tab may have no recognizable title even if a sliver of its stripe is visible.
        for (int index = 0; index < headers.Count; index++)
        {
            if (!_view.Pages[index].HeaderWarning) { continue; }
            var bounds = headers.Bounds(index, 1, offset);
            if (headers.Lane <= 0 || bounds.Left < 0 || bounds.Right > headers.Lane) { return true; }
        }
        return false;
    }

    private void RefreshOpenOverflow()
    {
        if (_overflowMenu is not { IsOpen: true }) { return; }
        for (int i = 0; i < _overflowItems.Count; i++)
        {
            var (page, item) = _overflowItems[i];
            if (page.Parent == _view) { UpdateOverflowItem(item, page, i); }
        }
    }

    internal void RefreshHeaderState()
    {
        RefreshOpenOverflow();
        if (_hoverOverflow) { RefreshHeaderTooltip(); }
        Invalidate(Affects.Paint);
    }

    private void UpdateOverflowItem(MenuItem item, TabPage page, int index)
    {
        string label = page.HeaderText.Length == 0 ? FormattableString.Invariant($"{index + 1}") : page.HeaderText;
        if (!_view.ShowHeaderToolTips && page.Text.Length > 0 && page.Text != label) { label += "\n" + page.Text; }
        item.Text = (page.HeaderWarning ? "Running \u00B7 " + label : label).Replace("&", "&&", StringComparison.Ordinal);
        item.ToolTipText = _view.ShowHeaderToolTips ? page.ToolTipText ?? page.Text : null;
        item.Icon = page.Icon;
        item.Checked = page == _view.SelectedPage;
    }

    private void TrackOverflowHover(PointF point)
    {
        bool hover = OverflowBounds.Contains(point);
        if (_hoverOverflow == hover) { return; }
        _hoverOverflow = hover;
        RefreshHeaderTooltip();
        Invalidate(Affects.Paint);
    }

    private bool PressOverflow(PointerEventArgs e, PointF point)
    {
        if (e.Button != PointerButton.Left || !OverflowBounds.Contains(point) || Surface?.Host is not { } host) { return false; }
        e.Handled = true;
        e.PreserveFocus = host.Root.FocusedControl is not null;
        OpenOverflow(host, keyboard: false, e.Invocation);
        return true;
    }

    private bool OpenOverflowFromKey(KeyEventArgs e)
    {
        if (e.Key != Key.Down || e.Modifiers != KeyModifiers.Alt || !HasHeaderOverflow
            || Surface?.Host is not { } host) { return false; }
        e.Handled = true;
        if (!e.IsRepeat) { OpenOverflow(host, keyboard: true, e.Invocation); }
        return true;
    }

    internal void OpenTabListFromKey(InvocationContext invocation)
    {
        if (_view.Pages.Count != 0 && Surface?.Host is { } host) OpenOverflow(host, keyboard: true, invocation);
    }

    private void OpenOverflow(WindowHost host, bool keyboard, InvocationContext invocation)
    {
        if (!CanTakeInput) { return; }
        var opener = new PopupOpener(this, part: _overflowIcon, bounds: () => OverflowBounds);
        if (opener.TryToggle(invocation)) { return; }
        DisposeOverflow();
        var menu = new Menu { WrapItemCaptions = !_view.ShowHeaderToolTips, Padding = new(0) };
        if (_view.TabContextMenuFactory is not null) menu.ContextMenuEntry = new TabContextRoute(this);
        if (_view.CompactHeaders)
        {
            menu.MaximumSize = new SizeF(Math.Clamp(host.Window?.Bounds.Width ?? 400, 220, 400), 0);
        }
        _overflowMenu = menu;
        _menuAnchoredToOverflow = HasHeaderOverflow;
        var attachment = Attachment;
        var pages = _view.Pages;
        for (int i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            var membership = page.Attachment;
            var item = new MenuItem();
            if (_view.TabContextMenuFactory is not null) item.ContextMenuEntry = new TabContextRoute(this, page);
            UpdateOverflowItem(item, page, i);
            _overflowItems.Add((page, item));
            item.Click += (_, _) =>
            {
                if (_overflowMenu == menu && Surface?.Host == host && Attachment == attachment && CanTakeInput
                    && page.Parent == _view && page.Attachment == membership && (!_menuAnchoredToOverflow || HasHeaderOverflow))
                {
                    _ = _view.ActivateHeader(page);
                }
                return default;
            };
            menu.Controls.Add(item);
        }
        _view.TabListMenuBuilder?.Invoke(menu);

        int selected = _view.SelectedIndex;
        var anchor = _menuAnchoredToOverflow ? OverflowBounds : LocalBounds;
        if (!_menuAnchoredToOverflow && (uint)selected < (uint)_count)
        {
            anchor = RectangleF.Intersect(anchor, TabBounds(selected));
        }
        var opened = menu.OpenAt(this, anchor, PopupSide.Below, keyboard, invocation,
            preserveParentFocus: host.Root.FocusedControl is not null,
            opener: opener);
        if (!opened.IsSuccess && _overflowMenu == menu) { DisposeOverflow(); }
    }

    private bool HasHeaderOverflow => HeadersWidth < LocalBounds.Width && LocalBounds.Height > 0;

    private void DisposeOverflow()
    {
        var menu = _overflowMenu;
        _overflowMenu = null;
        _menuAnchoredToOverflow = false;
        _overflowItems.Clear();
        menu?.Dispose();
    }

    protected override void OnDetached(Window window)
    {
        EndDrag(restore: false);
        DisposeTabContext();
        DisposeOverflow();
        _emptyPress = null;
        _firstEmptyClick = false;
        base.OnDetached(window);
    }

    private bool HandleCloseKey(KeyEventArgs e, out ValueTask close)
    {
        close = default;
        if (e.Key != Key.W || e.Modifiers != KeyModifiers.Control || _view.SelectedPage is not { CanClose: true } page)
        {
            return false;
        }

        e.Handled = true;
        if (!e.IsRepeat) { close = _view.RequestCloseAsync(page, page.Attachment, Surface?.Host); }
        return true;
    }
}
