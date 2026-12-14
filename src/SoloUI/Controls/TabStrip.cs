using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

/// <summary>
/// The painted tab strip of a <see cref="TabView"/>: one control for every tab, measured into prefix sums so painting and
/// hit testing find the visible tabs by binary search, scrolling when the tabs do not fit (section 22).
/// </summary>
internal sealed partial class TabStrip : Control, IDragCandidate
{
    private readonly TabView _view;
    private readonly Icon _close = Lucide.Get("x");
    private readonly Scroll _scroll;
    private readonly SoloUI.Visuals.Rows _rows = new();
    private bool _revealSelected;
    private readonly PressTracker _press = new();
    private TabPage? _pressedPage;
    private TabPage? _selectedBeforePress;
    private int _pressedAttachment;
    private WindowHost? _pressedHost;
    private bool _pressedClose;
    private PointerButton _pressedButton;
    private TabDrag? _drag;
    private PointF _pressHotspot;
    private int _hoverTab = -1;
    private bool _hoverClose;

    public TabStrip(TabView view)
    {
        _view = view;
        Focusable = true;
        _scroll = new(null, null, (_, _) => Invalidate(Affects.Paint));
        Composition.Add(_scroll, CompositionLayer.Content);
        Composition.Add(_rows, CompositionLayer.Content);
        Composition.Add(new TabsPart(this), CompositionLayer.Content);
    }

    public Control Owner => this;

    public DragCandidateKind Kind => DragCandidateKind.Item;

    // The keyboard mark belongs to the selected face, even in a native caption.
    protected internal override bool PaintsOwnFocusIndicator => true;

    private ThemeMetrics Metrics => EffectiveTheme.Metrics;

    // The room on each side of a tab's content, and the square its close button reserves, shown or not, so widths never
    // jump.
    private float Inset => Metrics.ButtonPadding;

    private float HeaderInset(float width) => _view.CompactHeaders && width < 72
        ? Math.Min(Inset, 5) : Inset;

    private static float CloseExtent => 18;
    private Alignment CaptionAlignment => _view.UseMacCaptionTabs ? Alignment.Center : Alignment.Start;

    // The tab under the pointer, while it is over the strip.
    private int HoverTab => IsPointerOver ? _hoverTab : -1;

    private float Offset => _scroll.Rendered.X;

    /// <summary>Scrolls the selected tab into view at the next arrangement, after the tabs were measured.</summary>
    public void RevealSelected()
    {
        _revealSelected = true;
        Invalidate(Affects.Measure | Affects.Paint);
    }

    /// <summary>Measures the tabs again after pages or their text or close buttons changed, keeping the selection in view.</summary>
    public void MetricsChanged()
    {
        if (_drag is { } drag && !IsDragLive(drag)) { EndDrag(restore: false); }
        RevealSelected();
        RefreshOpenOverflow();
    }

    internal bool HasSettledResizeHeaders =>
        !IsMeasureDirty && !IsLayoutDirty && !_press.IsPressed && _drag is null && _count == _view.Pages.Count;

    internal void PaintResize(in PaintContext context, SizeF size, float offset)
    {
        var headers = ProjectHeaders(size, context.Canvas.Scale);
        PrepareTabs(new(this, context.Theme, context.Font, context.Canvas.Scale, size,
            isPainting: true, paintTextRenderer: context.Canvas.Text), size, offset, headers);
        try { PaintTabs(context, size, offset, headers); }
        finally { _rows.Clear(); }
    }

    private void PaintTabs(in PaintContext context, SizeF size, float offset, HeaderLayout headers)
    {
        var theme = context.Theme;
        var bounds = new RectangleF(PointF.Empty, size);
        if (!_view.UsesWindowCaptionFace)
        {
            PaintStripFace(context.Canvas, bounds, theme);
        }
        using (context.Canvas.Clip(new RectangleF(0, 0, headers.Lane, size.Height)))
        {
            PaintHeaderFaces(context, size.Height, offset, headers);
            _rows.Paint(context);
        }
        var overflow = OverflowSlot(size, headers.Lane);
        PaintOverflow(context.Canvas, theme, overflow, IsPointerOver && _hoverOverflow,
            headers.Lane < size.Width && HasHiddenRunningTab(headers, offset));
        PaintKeyboardMark(context.Canvas, theme, size.Height, offset, headers, overflow);
    }

    private void PaintHeaderFaces(in PaintContext context, float height, float offset, HeaderLayout headers)
    {
        var theme = context.Theme;
        var hover = HoverTab;
        for (var index = headers.FirstVisible(offset); index >= 0 && index < headers.Count; index++)
        {
            var tab = headers.Bounds(index, height, offset);
            if (tab.X >= headers.Lane) { break; }
            if (!context.Damage.IntersectsWith(tab)) { continue; }
            var page = _view.Pages[index];
            if (page == _drag?.Page) { continue; }
            var selected = index == _view.SelectedIndex;
            PrepareHeader(theme, tab, page, selected, index == hover).PaintFace(context.Canvas);
        }
    }

    internal void RefreshHeaderTooltip()
    {
        if (!_view.ShowHeaderToolTips && !_view.AdaptiveCaptionHeaders) { return; }
        int index = HoverTab;
        ToolTipText = _hoverOverflow ? OverflowToolTipText()
            : _view.ShowHeaderToolTips && (uint)index < (uint)_view.Pages.Count ? _view.Pages[index].ToolTipText : null;
    }

    private string OverflowToolTipText() =>
        HasHiddenRunningTab(LiveHeaders, Offset) ? "Tabs \u00B7 Running work" : "Tabs";

    private HeaderWidths MeasureHeader(string text, bool canClose, Icon? icon)
    {
        var width = text.Length == 0 ? 0
            : MeasureText(text, new SizeF(float.PositiveInfinity, float.PositiveInfinity)).Width;
        float chrome = (2 * Inset) + (canClose ? CloseExtent : 0);
        float decoration = chrome + (icon is null ? 0 : Metrics.SmallIconSize + Metrics.IconGap);
        float natural = decoration + width;
        float readable = _view.AdaptiveCaptionHeaders
            ? MeasureIdentifyingFace(text, canClose, icon, width, chrome, natural) : chrome;
        float minimum = Math.Max(chrome * _view.HeaderMinimumWidthScale, readable);
        return new(Math.Max(natural, minimum), minimum, readable);
    }

    private static float RevealOffset(float start, float end, float width, float offset) =>
        Math.Min(start, end - offset > width ? end - width : offset);

    private float HeaderContentStart(RectangleF tab, RectangleF close)
    {
        float left = tab.X + HeaderInset(tab.Width);
        return _view.UseMacCaptionTabs && close.Width > 0 ? Math.Max(left, close.Right + 2) : left;
    }

    private RectangleF TabCaptionBounds(RectangleF tab, RectangleF close, Icon? icon)
    {
        float start = HeaderContentStart(tab, close) + (icon is null ? 0 : Metrics.SmallIconSize + Metrics.IconGap);
        float end = tab.Right - HeaderInset(tab.Width) - (_view.UseMacCaptionTabs ? 0 : close.Width);
        return new RectangleF(start, tab.Y, Math.Max(0, end - start), tab.Height);
    }

    private void PrepareTabs(PreparationContext context, SizeF size, float offset, HeaderLayout headers)
    {
        if (!context.IsPainting) { return; }
        _rows.Prepare(context);
        bool completed = false;
        try
        {
            var theme = context.Theme;
            for (int index = headers.FirstVisible(offset); index >= 0 && index < headers.Count; index++)
            {
                RectangleF tab = headers.Bounds(index, size.Height, offset);
                if (tab.X >= headers.Lane) { break; }
                TabPage page = _view.Pages[index];
                if (page == _drag?.Page) { continue; }
                var color = HeaderInk(theme, index == _view.SelectedIndex);
                var close = page.CanClose ? CloseBounds(tab) : RectangleF.Empty;
                _rows.AddText(page.HeaderText, TabCaptionBounds(tab, close, page.Icon), color, CaptionAlignment);
            }
            completed = true;
        }
        finally { if (!completed) { _rows.Clear(); } }
    }

    private sealed class TabsPart(TabStrip strip) : VisualPart
    {
        protected override IReadOnlyList<ControlPart> Dependencies => [strip._rows];

        public override void Prepare(PreparationContext context) =>
            strip.PrepareTabs(context, strip.LocalBounds.Size, strip.Offset, strip.LiveHeaders);

        public override SizeF Measure(SizeF available) => SizeF.Empty;

        public override void Arrange(RectangleF bounds) { }

        public override void Paint(in PaintContext context)
        {
            try { strip.PaintTabs(context, strip.LocalBounds.Size, strip.Offset, strip.LiveHeaders); }
            finally { strip._rows.Clear(); }
        }
    }

    protected override ValueTask OnPointerDown(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_touchHeader != 0) { return default; }
        var point = e.GetPosition(this);
        BeginEmptyPress(e, point);
        if (PressOverflow(e, point)) { return default; }
        var index = TabAt(point);
        if (e.Button == PointerButton.Right && index >= 0 && _view.TabContextMenuFactory is not null)
        {
            e.PreserveFocus = true;
            return default;
        }
        if (index < 0 || e.Button is not (PointerButton.Left or PointerButton.Middle))
        {
            return default;
        }

        // The press belongs to the page under it and to the part pressed, the tab or its close button.
        var page = _view.Pages[index];
        _selectedBeforePress = _view.SelectedPage;
        _pressedPage = page;
        _pressedAttachment = page.Attachment;
        _pressedHost = Surface?.Host;
        _pressedButton = e.Button;
        _pressedClose = e.Button == PointerButton.Left && IsOverClose(index, point);
        _press.PressPointer();
        if (e.Button == PointerButton.Left && !_pressedClose)
        {
            var tab = TabBounds(index);
            _pressHotspot = new PointF(point.X - tab.X, point.Y - tab.Y);
            // A press selects the tab at once; dragging it on reorders it.
            if (_view.ActivateHeader(page)) { e.PreserveFocus = true; }
            if (Surface is { } surface)
            {
                _ = surface.Router.RegisterDragCandidate(this, e.Gesture);
            }
        }

        return default;
    }

    protected override ValueTask OnPointerMove(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_touchHeader != 0) { return default; }
        TrackEmptyPress(e);
        if (_drag is null || _count == 0)
        {
            var point = e.GetPosition(this);
            TrackOverflowHover(point);
            var hover = TabAt(point);
            bool close = hover >= 0 && IsOverClose(hover, point);
            if (hover != _hoverTab || close != _hoverClose)
            {
                _hoverTab = hover;
                RefreshHeaderTooltip();
                _hoverClose = close;
                Invalidate(Affects.Paint);
            }

            return default;
        }

        FollowHeader(e.WindowPosition);
        e.Handled = true;
        return default;
    }

    protected override ValueTask OnPointerUp(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_touchHeader != 0) { return default; }
        if (_emptyPress is not null && e.Button == PointerButton.Left) { return FinishEmptyPress(e); }
        var page = _pressedPage;
        var onClose = _pressedClose;
        _pressedPage = null;
        if (_drag is not null)
        {
            FinishDrag(e.OutsideSurface ? null : e.WindowPosition);
            _press.Cancel();
            return default;
        }

        // Section 8: only a release inside the same part of the same page acts; anywhere else the press is cancelled.
        var point = e.GetPosition(this);
        var index = TabAt(point);
        var inside = !e.OutsideSurface && page is not null && IsPressLive(page) && e.Button == _pressedButton
            && index >= 0 && _view.Pages[index] == page && (!onClose || IsOverClose(index, point));
        if (!_press.ReleasePointer(inside) || page is null)
        {
            return default;
        }

        // The close request belongs to the membership and showing the press began in.
        var closes = (e.Button == PointerButton.Left && onClose) || e.Button == PointerButton.Middle;
        return page.CanClose && closes ? _view.RequestCloseAsync(page, _pressedAttachment, _pressedHost) : default;
    }

    /// <summary>
    /// Ends a press or drag of <paramref name="page"/> as it leaves the view: its gesture belonged to that membership, so the
    /// release, even if the page comes back meanwhile, acts on nothing.
    /// </summary>
    public void PageLeft(TabPage page)
    {
        if (page == _contextPage) DisposeTabContext();
        if (page != _pressedPage && page != _drag?.Page)
        {
            return;
        }

        _pressedPage = null;
        EndDrag(restore: false);
        _press.Cancel();
        Invalidate(Affects.Paint);
    }

    // Whether a press still belongs to the membership and showing it began in.
    private bool IsPressLive(TabPage page) =>
        page.Parent == _view && page.Attachment == _pressedAttachment && Surface?.Host == _pressedHost;

    protected override ValueTask OnWheel(WheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        _scroll.ConsumeHorizontalWheel(e, Metrics.TabHeight);

        return default;
    }

    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (OpenOverflowFromKey(e)) { return default; }
        if (HandleCloseKey(e, out var close)) { return close; }
        if (e.Modifiers == KeyModifiers.None && RevealTabStep(e.Key) is { } page)
        {
            _view.Select(page);
            e.Handled = true;
        }

        return default;
    }

    internal static Color ArtworkTint(Theme theme, bool selected) => selected ? theme.Foreground : theme.MutedForeground;

    private Color HeaderInk(Theme theme, bool selected) => selected
        ? _view.UseMacCaptionTabs ? theme.SecondaryForeground : theme.Foreground
        : _view.HeaderAppearance is null && _view.BreezeCaptionColors is { } colors
            ? colors.Foreground : theme.MutedForeground;

    private Color CaptionHover(Theme theme, VisualState state) =>
        _view.BreezeCaptionColors is { } colors && _view.HeaderAppearance is null
            ? Color.FromArgb(state == VisualState.Pressed ? 48 : 24, colors.Foreground)
            : theme.StateColor(theme.Card, state);

    /// <summary>Gets where tab <paramref name="index"/> is drawn now, in the strip's coordinates, scrolling included.</summary>
    internal RectangleF TabBounds(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _count);
        return LiveHeaders.Bounds(index, LocalBounds.Height, Offset);
    }

    internal RectangleF CloseBoundsOf(int index) => CloseBounds(TabBounds(index));

    private int TabAt(PointF point) => LocalBounds.Contains(point) && point.X < HeadersWidth
        ? LiveHeaders.FirstVisible(point.X + Offset) : -1;

    private bool IsOverClose(int index, PointF point) =>
        _view.Pages[index].CanClose && CloseBounds(TabBounds(index)).Contains(point);

    private RectangleF CloseBounds(RectangleF tab)
    {
        float available = _view.AdaptiveCaptionHeaders ? tab.Width / 3 : tab.Width;
        float width = Math.Min(CloseExtent, available);
        float height = Math.Min(CloseExtent, tab.Height);
        float inset = Math.Min(HeaderInset(tab.Width) / 2, tab.Width - width);
        float left = _view.UseMacCaptionTabs ? tab.Left + inset : tab.Right - inset - width;
        return new(left, tab.Y + (tab.Height - height) / 2, width, height);
    }
}
