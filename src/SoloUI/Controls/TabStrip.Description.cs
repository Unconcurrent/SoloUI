using System.Drawing;

namespace SoloUI.Controls;

internal sealed partial class TabStrip : IControlRecords
{
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.TabList;
        description.Name = _view.ToolTipText ?? "";
        description.Records = this;
    }

    object IControlRecords.SourceIdentity
    {
        get { VerifyDescriptionRecords(); return _view.Pages; }
    }
    int IControlRecords.Version => 0;
    int IControlRecords.OrderVersion
    {
        get { VerifyDescriptionRecords(); return _view.DesignPageOrderRevision; }
    }
    int IControlRecords.SelectionVersion
    {
        get { VerifyDescriptionRecords(); return _view.DesignSelectionRevision; }
    }
    int IControlRecords.Count
    {
        get { VerifyDescriptionRecords(); return _view.Pages.Count; }
    }
    int IControlRecords.SelectedCount
    {
        get { VerifyDescriptionRecords(); return _view.SelectedIndex >= 0 ? 1 : 0; }
    }
    long? IControlRecords.FocusedKey => HasKeyboardFocus && _view.SelectedIndex >= 0
        ? DescriptionKeyAt(_view.SelectedIndex) : null;
    long IControlRecords.GetKey(int index) => DescriptionKeyAt(index);
    int IControlRecords.IndexOfKey(long key) => DescriptionIndexOf(key);

    long? IControlRecords.HitTest(PointF point)
    {
        VerifyDescriptionRecords();
        var origin = WindowOrigin;
        int index = TabAt(new(point.X - origin.X, point.Y - origin.Y));
        return (uint)index < (uint)_view.Pages.Count ? DescriptionKeyAt(index) : null;
    }

    int IControlRecords.ReadSelectedKeys(Span<long> keys)
    {
        VerifyDescriptionRecords();
        if (keys.IsEmpty || _view.SelectedIndex < 0) { return 0; }
        keys[0] = DescriptionKeyAt(_view.SelectedIndex);
        return 1;
    }

    ControlDescription IControlRecords.Describe(long key)
    {
        int index = DescriptionIndexOf(key);
        if (index < 0) { throw new KeyNotFoundException("The tab no longer belongs to this strip."); }
        var description = Describe();
        description.Role = ControlRole.Tab;
        description.Name = _view.Pages[index].HeaderText;
        description.Records = null;
        var bounds = index < _count ? TabBounds(index) : RectangleF.Empty;
        var origin = WindowOrigin;
        description.Bounds = new(origin.X + bounds.X, origin.Y + bounds.Y, bounds.Width, bounds.Height);
        description.State &= ~(ControlDescriptionState.Focused | ControlDescriptionState.Selected);
        if (_view.SelectedIndex == index)
        {
            description.State |= ControlDescriptionState.Selected;
            if (HasKeyboardFocus) { description.State |= ControlDescriptionState.Focused; }
        }
        if (!bounds.IntersectsWith(new RectangleF(0, 0, HeadersWidth, LocalBounds.Height)))
        { description.State |= ControlDescriptionState.Offscreen; }
        description.Actions = ControlAction.Select | ControlAction.Focus | ControlAction.ScrollIntoView;
        return description;
    }

    ValueTask<bool> IControlRecords.PerformActionAsync(long key, ControlAction action, string? value)
    {
        int index = DescriptionIndexOf(key);
        if (index < 0) { throw new KeyNotFoundException("The tab no longer belongs to this strip."); }
        if (!CanPerformDescriptionAction(action, ControlAction.Select | ControlAction.Focus | ControlAction.ScrollIntoView))
        { return new(false); }
        if (action == ControlAction.ScrollIntoView)
        {
            if (index >= _count) { return new(false); }
            var headers = LiveHeaders;
            _scroll.SetOffset(new(RevealOffset(headers.Start(index), headers.End(index), headers.Lane, Offset), 0));
            return new(true);
        }
        _view.SelectedIndex = index;
        return new(action != ControlAction.Focus || Focus());
    }
}
