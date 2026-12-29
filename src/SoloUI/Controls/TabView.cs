using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI.Controls;

// Design: TabView.
// Look: Strip TabHeight high, Card fill, 1 px Border line at the bottom. Tab: ButtonPadding left and right, text 13,
//   an optional SmallIconSize icon IconGap before it, 1 px Border line at its end. Unselected tabs show
//   MutedForeground text and the Card hover mix when hovered. The selected tab fills Background, shows Foreground text
//   and a 1 px Primary line on top, and covers the strip's bottom line so it joins its page. CanClose tabs reserve an
//   18 square for a Ghost close button with a SmallIconSize x, shown on the selected and hovered tabs, so widths never
//   jump. SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
// Behaviour: Click selects on press; Ctrl+Tab and Ctrl+Shift+Tab cycle pages; Ctrl+PageUp and PageDown too. Dragging a
//   tab past the threshold reorders it live. Overflowing tabs scroll the strip with the wheel and keep the selected
//   tab in view. The close button runs TabClosing then TabClosed.
/// <summary>Pages selected by tabs (section 22).</summary>
/// <remarks>
/// <para>
/// A strip of tabs at the theme's tab height sits above the selected page; the other pages are hidden and keep their state.
/// Adding the first page selects it; removing the selected page selects the page that takes its place, else the one
/// before it. A page with <see cref="TabPage.CanClose"/> shows a close button; pressing it, or a middle click on the tab,
/// raises the cancellable <see cref="TabClosing"/>, then removes the page, without disposing it, and raises
/// <see cref="TabClosed"/>.
/// </para>
/// <para>
/// Ctrl+Tab and Ctrl+PageDown select the next page and Ctrl+Shift+Tab and Ctrl+PageUp the previous one, from anywhere in the
/// view; with the strip focused, Left, Right, Home and End move the selection. Tabs that do not fit scroll with the wheel,
/// and the selected tab is always scrolled into view. Dragging a tab along the strip reorders it; Escape restores the order.
/// </para>
/// </remarks>
public partial class TabView : Control
{
    internal override bool HasInvariantHoverPaint => UsesBasePaint && !HasVisualComposition;

    private readonly TabPageCollection _pages;
    private readonly TabStrip _strip;
    private readonly TrailingBand _trailing;
    internal Control? CaptionHeader { get; }
    private TabPage? _selected;
    private TabPage? _declaredPage;
    private int _selectedIndex = -1;
    private bool _updatingPage;
    private readonly ValueChangeEvent<EventArgs> _selectedIndexChanged;
    private readonly UIEvent<TabClosingEventArgs> _tabClosing;
    private readonly UIEvent<TabClosedEventArgs> _tabClosed;
    private readonly UIEvent<EventArgs> _emptyStripDoubleClick;
    private HashSet<CloseRequest>? _pendingClose;
    internal int DesignSelectionRevision { get; private set; }
    internal int DesignPageMembershipRevision { get; private set; }
    internal int DesignPageOrderRevision { get; private set; }
    internal TabPage? DesignDeclaredPage => _declaredPage;
    internal TabStrip DesignTabStrip => _strip;
    internal Func<Control, bool>? SelectionStripeFocus { get; init; }
    internal Action? HeaderActivated { get; init; }
    private readonly Func<TabPage, Menu?>? _tabContextMenuFactory;
    /// <summary>Appends application-specific commands to the tab-list menu opened from the strip overflow button.</summary>
    public Action<Menu>? TabListMenuBuilder { get; init; }

    internal Func<TabPage, Menu?>? TabContextMenuFactory
    {
        get => _tabContextMenuFactory;
        init
        {
            _tabContextMenuFactory = value;
            if (value is not null) _strip.EnableTabContext();
        }
    }

    internal ValueTask<bool> OpenSelectedTabContext(InvocationContext invocation) =>
        _strip.OpenSelectedTabContext(invocation, null, null);
    internal ValueTask<bool> ToggleSelectedTabContext(InvocationContext invocation, Control opener, Func<TabPage, Menu?> factory) =>
        _strip.OpenSelectedTabContext(invocation, opener, factory);
    internal void DismissTabMenus() => _strip.DismissTabMenus();
    internal void OpenTabListFromKey(InvocationContext invocation) => _strip.OpenTabListFromKey(invocation);
    internal bool ShowHeaderToolTips { get; init; } = true;
    internal bool CompactHeaders { get; init; }
    internal bool UseMacCaptionTabs { get; init; }
    internal CaptionColors? BreezeCaptionColors => CaptionHeader?.Window?.MergedBreezeCaptionColors;
    internal bool UsesWindowCaptionFace => CaptionHeader is not null &&
        (UseMacCaptionTabs || HeaderAppearance is not null || BreezeCaptionColors.HasValue);

    /// <summary>Gets or initializes custom tab painting within the standard header layout.</summary>
    public TabHeaderAppearance? HeaderAppearance { get; init; }
    internal float HeaderMinimumWidthScale { get; init; } = 1;
    internal bool AdaptiveCaptionHeaders { get; init; }
    internal bool ShowSelectionStripe => SelectionStripeFocus is not { } admits ||
        Surface?.KeyboardRecipient is { HasKeyboardFocus: true } focused && admits(focused);
    internal override bool PaintsDescendantKeyboardFocus => SelectionStripeFocus is not null;
    internal override void InvalidateDescendantKeyboardFocus() => _strip.Invalidate(Affects.Paint);
    internal Control DesignTrailingBand => _trailing;

    /// <summary>Creates a view without pages.</summary>
    public TabView() : this(false) { }

    internal TabView(bool separateCaption)
    {
        _selectedIndexChanged = new(this, DeliverSelectionChanged);
        _tabClosing = new(this);
        _tabClosed = new(this);
        _emptyStripDoubleClick = new(this);
        _pages = new TabPageCollection(this);
        _strip = new TabStrip(this);
        _trailing = new TrailingBand(this);
        if (separateCaption)
        {
            CaptionHeader = new CaptionTabHeader(this);
        }
        else
        {
            AddPart(_strip, above: false);
            AddPart(_trailing, above: false);
        }
    }

    /// <summary>Occurs after the selected page changed, by the user or by code.</summary>
    /// <exception cref="ObjectDisposedException">Subscribed after the view was disposed.</exception>
    public event UIHandler<EventArgs>? SelectedIndexChanged
    {
        add => _selectedIndexChanged.Add(value);
        remove => _selectedIndexChanged.Remove(value);
    }

    /// <summary>Occurs when the user asks to close a page; set <see cref="TabClosingEventArgs.Cancel"/> to keep it.</summary>
    /// <exception cref="ObjectDisposedException">Subscribed after the view was disposed.</exception>
    public event UIHandler<TabClosingEventArgs>? TabClosing
    {
        add => _tabClosing.Add(value);
        remove => _tabClosing.Remove(value);
    }

    /// <summary>Occurs after a page the user closed was removed; the page is detached, not disposed.</summary>
    /// <exception cref="ObjectDisposedException">Subscribed after the view was disposed.</exception>
    public event UIHandler<TabClosedEventArgs>? TabClosed
    {
        add => _tabClosed.Add(value);
        remove => _tabClosed.Remove(value);
    }

    /// <summary>Occurs after a primary double-click completes in the empty space beside the tab headers.</summary>
    /// <exception cref="ObjectDisposedException">Subscribed after the view was disposed.</exception>
    public event UIHandler<EventArgs>? EmptyStripDoubleClick
    {
        add => _emptyStripDoubleClick.Add(value);
        remove => _emptyStripDoubleClick.Remove(value);
    }

    internal ValueTask RaiseEmptyStripDoubleClick() => _emptyStripDoubleClick.InvokeAsync(EventArgs.Empty);

    /// <summary>Gets the pages, in tab order.</summary>
    public TabPageCollection Pages
    {
        get => _pages;
        init => _pages.MoveFrom(value);
    }


    /// <summary>Gets or sets optional content at the trailing edge of the tab band.</summary>
    /// <remarks>
    /// The band reserves room for the headers and overflow first. Trailing content takes its desired width from the remainder.
    /// </remarks>
    /// <exception cref="ArgumentException">Set to a tab page, which belongs in <see cref="Pages"/>.</exception>
    /// <exception cref="InvalidOperationException">The content already has another parent.</exception>
    /// <exception cref="ObjectDisposedException">The view or the content is disposed.</exception>
    public Control? TrailingContent
    {
        get => _trailing.Slot.Content;
        set
        {
            VerifyMutable();
            if (value is TabPage) { throw new ArgumentException("Add tab pages to Pages.", nameof(value)); }
            _trailing.Slot.Set(value);
        }
    }

    /// <summary>Gets the design declarations for this control's content.</summary>
    public static new DesignTable<TabView> DesignInfo { get; } = DesignTable.Extend<TabView>(
            Control.DesignInfo, static () => new TabView())
        .CodeOnly(nameof(HeaderAppearance), "Application code initializes the tab paints and indicators.")
        .CodeOnly(nameof(TabListMenuBuilder), "Application code adds commands to the tab-list menu.")
        .Slot(nameof(TrailingContent), static view => view.TrailingContent, static (view, value) => view.TrailingContent = value)
        .Collection<TabPage>(nameof(Pages), static control => control.Pages,
            static (owner, index, item) => owner.Pages.Insert(index, item),
            static (owner, index) => owner.Pages.RemoveAt(index))
        .Value(nameof(SelectedIndex), static view => view.SelectedIndex, static (view, value) => view.SelectedIndex = value,
            static (TabView view, out int value) => view.TryGetDeclaredIndex(out value),
            static view => view.ResetSelectedIndex(), CodeWriters.WholeNumber)
        .Event<EventArgs>(nameof(SelectedIndexChanged), static (view, handler) => view.SelectedIndexChanged += handler,
            static (view, handler) => view.SelectedIndexChanged -= handler, isDefault: true)
        .Event<TabClosingEventArgs>(nameof(TabClosing), static (view, handler) => view.TabClosing += handler,
            static (view, handler) => view.TabClosing -= handler, isDefault: false)
        .Event<TabClosedEventArgs>(nameof(TabClosed), static (view, handler) => view.TabClosed += handler,
            static (view, handler) => view.TabClosed -= handler, isDefault: false)
        .Event<EventArgs>(nameof(EmptyStripDoubleClick), static (view, handler) => view.EmptyStripDoubleClick += handler,
            static (view, handler) => view.EmptyStripDoubleClick -= handler, isDefault: false)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the position of the selected page; -1 only when there are no pages.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Not the position of a page, or not -1 for a view without pages.</exception>
    /// <exception cref="ObjectDisposedException">The view is disposed.</exception>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            VerifyMutable();
            var valid = _pages.Count == 0 ? value == -1 : value >= 0 && value < _pages.Count;
            if (!valid)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Not the position of a page.");
            }

            var page = value < 0 ? null : _pages[value];
            RestoreDesignSelection(page, page);
        }
    }

    private bool TryGetDeclaredIndex(out int value)
    {
        value = _declaredPage is { } page ? _pages.IndexOf(page) : -1;
        return value >= 0;
    }

    private void ResetSelectedIndex()
    {
        RestoreDesignSelection(_pages.Count > 0 ? _pages[0] : null, null);
    }

    internal void RestoreDesignSelection(TabPage? selected, TabPage? declaration)
    {
        VerifyMutable();
        if ((selected is null ? _pages.Count != 0 : selected.Parent != this) ||
            declaration is not null && declaration.Parent != this)
        {
            throw new InvalidOperationException("The selected or declared page has left this tab view.");
        }
        SetDeclaredPage(declaration);
        SyncSelection(selected);
    }

    private void SetDeclaredPage(TabPage? page)
    {
        if (_declaredPage == page) { return; }
        _declaredPage = page;
        DesignSelectionRevision++;
    }

    /// <summary>Gets the selected page, or null when there are no pages.</summary>
    public TabPage? SelectedPage => _selected;

    /// <summary>Runs when the selected page changed, before the <see cref="SelectedIndexChanged"/> handlers.</summary>
    /// <param name="e">Empty arguments.</param>
    /// <returns>A task the framework observes.</returns>
    protected virtual ValueTask OnSelectedIndexChanged(EventArgs e) => default;

    /// <summary>Measures the strip and the selected page below it.</summary>
    /// <param name="available">The room offered.</param>
    /// <returns>The desired size.</returns>
    protected override SizeF MeasureCore(SizeF available)
    {
        var padding = Padding;
        var room = padding.Inset(available);
        var band = CaptionHeader is null ? MeasureHeader(room.Width) : SizeF.Empty;
        var page = _selected?.Measure(new SizeF(room.Width, MathF.Max(0, room.Height - band.Height))) ?? SizeF.Empty;
        return MeasurePageAndStrip(band, page);
    }

    private SizeF MeasureHeader(float width)
    {
        var trailing = _trailing.Measure(TabBandOffer(width));
        _strip.Measure(TabBandOffer(MathF.Max(0, width - trailing.Width)));
        return MeasureBand(_strip.ResizeHeaderWidth, width, trailing);
    }

    internal override bool HasWidthDependentHeight => _selected is { Visible: true, HasWidthDependentAutoHeight: true };

    internal override float HeightForArrangedWidth(float width, float measuredHeight) =>
        HeightForTabsWidth(width, measuredHeight, _trailing.DesiredSize, SettledAlignedHeight);

    internal float HeightForTabsWidth(float width, float measuredHeight, SizeF trailing, ReadAlignedHeight aligned)
    {
        if (_selected is not { Visible: true } page) { return measuredHeight; }
        if (CaptionHeader is not null) { trailing = SizeF.Empty; }
        var band = CaptionHeader is null
            ? MeasureBand(_strip.ResizeHeaderWidth, MathF.Max(0, width - Padding.Horizontal), trailing)
            : SizeF.Empty;
        var (_, body, _) = TabSlots(new SizeF(width, band.Height + Padding.Vertical), band.Height, trailing.Width);
        float height = aligned(page, body.X, body.Width, Alignment.Stretch);
        return ProjectedDesiredSize(MeasurePageAndStrip(band, new SizeF(body.Width, height))).Height;
    }

    internal SizeF? MeasureToolboxBand(float projectedWidth)
    {
        // A strip can grow within the existing layout. A changed owner measure would require projecting ancestors too.
        var strip = MeasureBand(projectedWidth, Padding.Inset(SettledMeasureRoom).Width, _trailing.DesiredSize);
        return KeepsMeasuredSize(MeasurePageAndStrip(strip, _selected?.DesiredSize ?? SizeF.Empty)) ? strip : null;
    }

    internal static SizeF TabBandOffer(float width) => new(width, float.PositiveInfinity);

    internal SizeF MeasureBand(float projectedWidth, float offeredWidth, SizeF trailing) =>
        new(LayoutRounding.CeilingSize(Math.Min(projectedWidth + trailing.Width, offeredWidth), Surface?.Scale ?? 1f),
            MathF.Max(_strip.DesiredSize.Height, trailing.Height));

    internal SizeF MeasurePageAndStrip(SizeF strip, SizeF page) =>
        Padding.Outset(new SizeF(MathF.Max(strip.Width, page.Width), page.Height), strip.Height);

    /// <summary>Places the strip at the top and the selected page below it, filling the rest.</summary>
    /// <param name="size">The view's size.</param>
    protected override void ArrangeCore(SizeF size)
    {
        var desired = CaptionHeader is null ? _trailing.DesiredSize : SizeF.Empty;
        float height = CaptionHeader is null ? MathF.Max(_strip.DesiredSize.Height, desired.Height) : 0;
        var (strip, body, trailing) = TabSlots(size, height, desired.Width);
        if (CaptionHeader is null)
        {
            _strip.ArrangeExact(strip);
            _trailing.ArrangeExact(trailing);
        }
        _selected?.ArrangeAligned(body, Alignment.Stretch, Alignment.Stretch);
    }

    internal (RectangleF Strip, RectangleF Body, RectangleF Trailing) TabSlots(
        SizeF size, float bandHeight, float trailingWidth, float? headerWidth = null)
    {
        var padding = Padding;
        var room = padding.Inset(size);
        float height = MathF.Min(room.Height, bandHeight);
        float stripWidth = room.Width;
        if (trailingWidth > 0)
        {
            float scale = Surface?.Scale ?? 1f;
            int left = LayoutRounding.PhysicalEdge(padding.Left, scale);
            int right = LayoutRounding.PhysicalEdge(padding.Left + room.Width, scale);
            int width = right - left;
            int headers = LayoutRounding.PhysicalEdge(headerWidth ?? _strip.ResizeHeaderWidth, scale);
            int overflowRoom = (int)Math.Min(width, 2L * LayoutRounding.PhysicalEdge(height, scale));
            int reserved = Math.Min(headers, overflowRoom);
            int trailing = Math.Min(width - reserved, LayoutRounding.PhysicalEdge(trailingWidth, scale));
            float split = LayoutRounding.LogicalEdge(right - trailing, scale);
            stripWidth = Math.Clamp(split - padding.Left, 0, room.Width);
        }
        return (new(padding.Left, padding.Top, stripWidth, height),
            new(padding.Left, padding.Top + height, room.Width, MathF.Max(0, room.Height - height)),
            new(padding.Left + stripWidth, padding.Top, room.Width - stripWidth, height));
    }

    /// <summary>Cycles the pages on Ctrl+Tab, Ctrl+Shift+Tab, Ctrl+PageDown and Ctrl+PageUp from anywhere in the view.</summary>
    /// <param name="e">The key arguments.</param>
    /// <returns>A completed task.</returns>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var step = (e.Key, e.Modifiers) switch
        {
            (Key.Tab, KeyModifiers.Control) or (Key.PageDown, KeyModifiers.Control) => 1,
            (Key.Tab, KeyModifiers.Control | KeyModifiers.Shift) or (Key.PageUp, KeyModifiers.Control) => -1,
            _ => 0,
        };
        if (step != 0 && _pages.Count > 0)
        {
            Select(_pages[(_selectedIndex + step + _pages.Count) % _pages.Count]);
            e.Handled = true;
        }

        return default;
    }

    /// <summary>Keeps the selection when a page arrives: the first page is selected, others keep the selected page.</summary>
    /// <param name="control">The page that arrived.</param>
    protected override void OnControlAdded(Control control)
    {
        if (control is not TabPage page)
        {
            return;
        }

        DesignPageMembershipRevision++;
        DesignPageOrderRevision++;
        if (!page.IsDisposingOrDisposed)
        {
            page.Visible = false;
        }

        _strip.MetricsChanged();
        SyncSelection(_selected ?? page);
    }

    /// <summary>
    /// Keeps the selection when a page leaves: removing the selected page selects the one that takes its place, else the
    /// one before it, else none. A page that left, and is not being disposed, is shown again, as it is no longer this
    /// view's to hide.
    /// </summary>
    /// <param name="control">The page that left.</param>
    protected override void OnControlRemoved(Control control)
    {
        if (control is not TabPage page)
        {
            return;
        }

        DesignPageMembershipRevision++;
        DesignPageOrderRevision++;
        if (!page.IsDisposingOrDisposed)
        {
            page.Visible = true;
        }

        if (_declaredPage == page) { SetDeclaredPage(null); }
        _strip.PageLeft(page);
        _strip.MetricsChanged();
        if (page != _selected)
        {
            SyncSelection(_selected);
            return;
        }

        // Edge case: the selected page left; the page now at its position follows, else the last one, else none.
        var replacement = _pages.Count == 0 ? null : _pages[Math.Min(Math.Max(_selectedIndex, 0), _pages.Count - 1)];
        SyncSelection(replacement);
    }
    /// <summary>Releases pending tab identities while accepted handlers finish under the application event boundary.</summary>
    private protected override CleanupFailures ReleaseFrameworkState()
    {
        _pendingClose?.Clear();
        return base.ReleaseFrameworkState();
    }

    /// <summary>Moves a page, as reordering by dragging does; the selection stays on its page.</summary>
    internal void MovePage(int from, int to)
    {
        MovePublicChild(from, to);
        if (from != to) { DesignPageOrderRevision++; }
        _strip.MetricsChanged();
        SyncSelection(_selected);
    }

    internal void SwapPages(int from, int to)
    {
        if (from == to) { return; }
        MovePublicChild(from, to);
        if (Math.Abs(to - from) > 1) { MovePublicChild(to - Math.Sign(to - from), from); }
        DesignPageOrderRevision++;
        _strip.MetricsChanged();
        SyncSelection(_selected);
    }

    /// <summary>Shows <paramref name="page"/> and hides the others, as the user or code selects it.</summary>
    internal void Select(TabPage? page)
    {
        if (page is not null && page.Parent != this)
        {
            return;
        }

        SyncSelection(page);
    }

    internal bool ActivateHeader(TabPage page)
    {
        Select(page);
        if (_selected != page || HeaderActivated is not { } selected) { return false; }
        selected();
        return true;
    }

    /// <summary>Remeasures the strip when a page's tab text or close button changed.</summary>
    internal void PageMetadataChanged() => _strip.MetricsChanged();
    internal void PageHeaderPaintChanged() => _strip.RefreshHeaderState();
    // The one place the selection changes: the selected page and its position are stored, the pages' visibility follows,
    // and the change is raised whenever the selected page or its position changed, including by pages moving before it.
    private void SyncSelection(TabPage? page)
    {
        TabPage? initial = _selected;
        int initialIndex = _selectedIndex;
        int index = page is null ? -1 : _pages.IndexOf(page);
        _selected = index < 0 ? null : page;
        _selectedIndex = index;
        if (_selected != initial) { DesignSelectionRevision++; }
        if (_updatingPage || (_selected == initial && index == initialIndex))
        {
            NotifyDesignTabSelection();
            return;
        }

        CleanupFailures failures = default;
        _updatingPage = true;
        try
        {
            // A callback can select another page during focus or visibility changes. Finish the visual transition
            // against the latest selection before publishing it.
            TabPage? shown = initial;
            while (shown != _selected && !IsDisposingOrDisposed)
            {
                if (shown is not null && shown.Parent == this && !shown.IsDisposingOrDisposed)
                {
                    if (Surface is { FocusedControl: { } focused } surface && IsInside(focused, shown))
                    {
                        failures.Add(surface.ChangeFocusCapturing(_strip));
                    }
                    if (shown != _selected && shown.Parent == this && !shown.IsDisposingOrDisposed)
                    {
                        failures.Capture(shown, static tab => tab.Visible = false);
                    }
                }

                shown = _selected;
                if (shown is not null && shown.Parent == this && !shown.IsDisposingOrDisposed)
                {
                    failures.Capture(shown, static tab => tab.Visible = true);
                }
            }
        }
        finally { _updatingPage = false; }

        if (!IsDisposingOrDisposed && (_selected != initial || _selectedIndex != initialIndex))
        {
            _strip.RevealSelected();
            Invalidate(Affects.Measure | Affects.Paint);
            failures.Capture(_selectedIndexChanged, static changed => changed.Raise(EventArgs.Empty));
        }
        NotifyDesignTabSelection();
        failures.ThrowIfAny();
    }

    private void NotifyDesignTabSelection() => Window?.ActiveDesignSurface?.TabSelectionChanged?.Invoke(this);

    /// <summary>Asks to close <paramref name="page"/>: the closing handlers may keep it; otherwise it is removed.</summary>
    /// <param name="page">The page.</param>
    /// <param name="attachment">The page's attachment when the user pressed its tab.</param>
    /// <param name="host">The host of the showing the press was in.</param>
    internal async ValueTask RequestCloseAsync(TabPage page, int attachment, WindowHost? host)
    {
        if (host is null || !IsSameTab(page, attachment, host)) { return; }
        CloseRequest request = new(page, attachment, host);
        var pending = _pendingClose ??= [];
        if (!pending.Add(request)) { return; }
        try
        {
            var closing = new TabClosingEventArgs(page);
            await _tabClosing.InvokeAsync(closing);
            if (!closing.Cancel && IsSameTab(page, attachment, host) && _pages.Remove(page) && CanDeliverOwnedEvent)
            {
                await _tabClosed.InvokeAsync(new TabClosedEventArgs(page));
            }
        }
        finally { pending.Remove(request); }
    }

    // The page is still this view's, in the same membership and window showing.
    private bool IsSameTab(TabPage page, int attachment, WindowHost? host) =>
        page.Parent == this && page.Attachment == attachment && Surface?.Host == host && !IsDisposingOrDisposed;

    private static bool IsInside(Control control, Control ancestor)
    {
        for (Control? current = control; current is not null; current = current.Parent)
        {
            if (current == ancestor)
            {
                return true;
            }
        }

        return false;
    }

    private ValueTask DeliverSelectionChanged(object sender, EventArgs e) => OnSelectedIndexChanged(e);

    private readonly record struct CloseRequest(TabPage Page, int Attachment, WindowHost Host);
}
