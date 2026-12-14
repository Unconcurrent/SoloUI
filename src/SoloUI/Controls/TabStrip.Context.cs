using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

internal sealed partial class TabStrip
{
    private Menu? _tabContextMenu;
    private TabPage? _contextPage;

    internal void EnableTabContext() => ContextMenuEntry = new TabContextRoute(this);

    internal ValueTask<bool> OpenSelectedTabContext(InvocationContext invocation, Control? anchor,
        Func<TabPage, Menu?>? factory) =>
        _view.SelectedPage is { } page ? OpenTabContext(anchor ?? this, null, invocation, page, factory) : new(false);

    internal void DismissTabMenus()
    {
        _tabContextMenu?.Close();
        _overflowMenu?.Close();
    }

    private void DisposeTabContext()
    {
        var old = _tabContextMenu;
        _tabContextMenu = null;
        _contextPage = null;
        old?.Dispose();
    }

    private async ValueTask<bool> OpenTabContext(Control source, PointF? point, InvocationContext invocation, TabPage? target,
        Func<TabPage, Menu?>? factory = null)
    {
        if (target is null)
        {
            if (source == this) target = point is { } pointer ? PageAt(pointer) : _view.SelectedPage;
            else if (source is Menu menu && menu.Highlighted is { } item)
            {
                target = _overflowItems.Find(candidate => candidate.Item == item).Page;
                source = item;
            }
        }

        if (target is null || target.Parent != _view || source.Surface?.Host is not { } host) return false;
        var opener = new PopupOpener(source, target, factory is null ? PointerButton.Right : PointerButton.Left);
        if (opener.TryToggle(invocation)) return true;
        if ((factory ?? _view.TabContextMenuFactory)?.Invoke(target) is not { } context) return false;

        DisposeTabContext();
        _tabContextMenu = context;
        _contextPage = target;
        var anchor = point is { } local ? new RectangleF(local, SizeF.Empty) : KeyboardContextAnchor(source, target);
        var result = context.OpenAt(source, anchor, PopupSide.Below, keyboard: point is null, invocation,
            preserveParentFocus: true, opener: opener);
        if (result.IsSuccess) return context.IsOpen;

        DisposeTabContext();
        await host.Application.ReportBuiltInFailureAsync(source, result.Error);
        return false;
    }

    private RectangleF KeyboardContextAnchor(Control source, TabPage page)
    {
        if (source != this) return source.LocalBounds;
        int index = _view.Pages.IndexOf(page);
        if ((uint)index < (uint)_count)
        {
            var tab = RectangleF.Intersect(TabBounds(index), new RectangleF(0, 0, HeadersWidth, LocalBounds.Height));
            if (tab.Width > 0) return tab;
        }
        return HasHeaderOverflow ? OverflowBounds : LocalBounds;
    }

    private TabPage? PageAt(PointF point)
    {
        int index = TabAt(point);
        return (uint)index < (uint)_view.Pages.Count ? _view.Pages[index] : null;
    }

    private sealed class TabContextRoute(TabStrip strip, TabPage? page = null) : IContextMenu
    {
        public ValueTask<bool> OpenFor(Control source, PointF? anchor, InvocationContext invocation) =>
            page is not null && anchor is { } point && !source.LocalBounds.Contains(point)
                ? new(false) : strip.OpenTabContext(source, anchor, invocation, page);
    }
}
