using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private PointF? _armedToolboxPoint;
    private ToolboxGroupBoxSite? _armedToolboxGroupBox;

    private readonly record struct ToolboxGroupBoxSite(GroupBox Owner, int Attachment, PointF Point);

    private bool HandleArmedToolboxPointer(PointerEventArgs pointer, DesignSurface surface)
    {
        if (_placementCard is not { } card) { return false; }
        if (pointer.OutsideSurface)
        {
            HideArmedToolboxProjection();
            return true;
        }

        _armedToolboxPoint = pointer.WindowPosition;
        ReadArmedToolboxProjection(surface);
        if (pointer.Button == PointerButton.Left && (pointer.Buttons & PointerButtons.Left) != 0 &&
            surface.TrackPointerGesture(pointer) is not null && surface.HitTest(pointer.WindowPosition) is { } hit)
        {
            _ = PlaceAt(ResolveTitleBarHit(hit) ?? hit, pointer.WindowPosition);
        }
        return true;
    }

    private void ReadArmedToolboxProjection(DesignSurface surface)
    {
        if (_placementCard is not { } card || _armedToolboxPoint is not { } point || surface.HitTest(point) is not { } hit)
        {
            SetToolboxImage(null);
            DisposeRegisteredStack(ref _armedRegisteredStack);
            SetToolboxModel(null);
            _surface?.PresentToolboxTree(null);
            return;
        }
        var target = ReadSemanticToolboxTarget(card.Entry, hit, point);
        var model = ReadToolboxModel(card, target);
        SetToolboxModel(model);
        if (UsesStockBarPart(card.Entry)) { _status.Text = DescribeBarPart(card.Entry, model.HasValue); }
        if (UsesStockMenuTitle(card.Entry)) { _status.Text = DescribeMenuTitle(model.HasValue); }
        if (UsesEmptyContextMenuCard(card.Entry))
        {
            _status.Text = DescribeContextMenuPlacement(hit, target);
        }
        _ = PresentToolboxTree(card, target);
        _armedToolboxGroupBox = ReadToolboxGroupBoxSite(card.Entry, hit, point, _armedToolboxGroupBox);
        var image = ReadToolboxPlacementImage(card, hit, point, _armedToolboxVisual, useHotspot: false,
            _armedToolboxGroupBox, ref _armedRegisteredStack);
        SetToolboxImage(image);
    }

    private void HideArmedToolboxProjection()
    {
        _armedToolboxPoint = null;
        _armedToolboxGroupBox = null;
        SetToolboxImage(null);
        DisposeRegisteredStack(ref _armedRegisteredStack);
        SetToolboxModel(null);
        _surface?.PresentToolboxTree(null);
    }

    private SelectionOverlay.ToolboxImageState? ReadToolboxPlacementImage(ToolboxCard card, Control hit,
        PointF point, ToolboxDragVisual? visual, bool useHotspot, ToolboxGroupBoxSite? groupBox, ref RegisteredStackPreview? registered)
    {
        if (ReadRegisteredStack(card, hit) is { } owner)
        {
            return ReadRegisteredStackImage(card, owner, ref registered);
        }
        DisposeRegisteredStack(ref registered);
        return visual is null ? null : ReadToolboxImage(card.Entry, hit, point, visual, useHotspot, groupBox);
    }

    private void ClearArmedToolboxVisual()
    {
        HideArmedToolboxProjection();
        if (_surface is { } surface) { surface.ToolboxPointerLeft = null; }
        var visual = _armedToolboxVisual;
        _armedToolboxVisual = null;
        visual?.Dispose();
    }

    private SelectionOverlay.ToolboxImageState? ReadToolboxImage(DesignCatalog.ToolboxEntry entry, Control hit,
        PointF point, ToolboxDragVisual visual, bool useHotspot, ToolboxGroupBoxSite? groupBox)
    {
        if (UsesEmptyContextMenuCard(entry) || IsGridCellEntry(entry)) { return null; }
        var owner = groupBox is { } slot ? ReadLiveToolboxGroupBox(slot, hit) : ReferenceEquals(entry.Table, ContextMenu.DesignInfo)
            ? ReadContextMenuTarget(hit) : ReadFloatingToolboxDestination(entry, hit);
        if (owner is null || visual.ImageAt(owner) is not { } prospective) { return null; }
        var bounds = ReadToolboxBounds(owner, point, visual, useHotspot);
        if (bounds.IsEmpty) { return null; }
        var clip = WindowFrame.ClipOf(owner);
        if (groupBox is not null && !ToolboxImageIntersectsClip(bounds, clip, owner.Surface!.Scale)) { return null; }
        var damage = Rectangle.Intersect(clip, _overlay.Damage(bounds));
        var group = ReferenceEquals(entry.Table, GroupBox.DesignInfo) && _catalog.ReadToolboxPreview(entry.Table) is null &&
            visual.Specimen is GroupBox candidate && candidate.Content is null
            ? candidate : null;
        return damage.Width > 0 && damage.Height > 0
            ? new(prospective, bounds, clip, damage, group, owner, ReadEmptyToolboxRadio(entry, visual), ReadToolboxText(entry, visual))
            : null;
    }

    private Control? ReadToolboxText(DesignCatalog.ToolboxEntry entry, ToolboxDragVisual visual)
    {
        if (_catalog.ReadToolboxPreview(entry.Table) is not null) { return null; }
        return visual.Specimen switch
        {
            Label { HasStockDesignMoveLayout: true } label when ReferenceEquals(entry.Table, Label.DesignInfo) => label,
            LinkLabel link when ReferenceEquals(entry.Table, LinkLabel.DesignInfo) => link,
            ToggleButton { Checked: false } button when ReferenceEquals(entry.Table, ToggleButton.DesignInfo) => button,
            _ => null,
        };
    }

    private RadioButton? ReadEmptyToolboxRadio(DesignCatalog.ToolboxEntry entry, ToolboxDragVisual visual) =>
        ReferenceEquals(entry.Table, RadioButton.DesignInfo) && _catalog.ReadToolboxPreview(entry.Table) is null &&
        visual.Specimen is RadioButton { Text.Length: 0, IsChecked: false } radio ? radio : null;

    private (Control Owner, DesignMember Member)? ReadToolboxPlacementSite(Control hit, Type childType)
    {
        for (Control? owner = hit; owner is not null; owner = owner.Parent)
        {
            if (IsLiveAuthoringOwner(owner) &&
                FirstVacantContent(owner, owner.Design, childType, forPlacement: true) is { } member)
            {
                return (owner, member);
            }
        }
        return null;
    }

    private Control? ReadFloatingToolboxDestination(DesignCatalog.ToolboxEntry entry, Control hit)
    {
        if (!entry.IsControl || IsSemanticToolboxEntry(entry) || typeof(Menu).IsAssignableFrom(entry.Type) ||
            typeof(Popup).IsAssignableFrom(entry.Type)) { return null; }
        if (ReadToolboxPlacementSite(hit, entry.Type) is not { } site) { return null; }
        var (owner, member) = site;
        return owner is Window && ReferenceEquals(member, _windowControls) ||
            (owner is Panel || owner.GetType() == typeof(StackPanel)) && member is IDesignItems ? owner : null;
    }

    private static RectangleF ReadToolboxBounds(Control owner, PointF point, ToolboxDragVisual visual, bool useHotspot)
    {
        float scale = owner.Surface!.Scale;
        if (owner is not (StackPanel or GroupBox)) { return new(ToolboxPlacementPoint(visual, point, useHotspot, scale), visual.Size); }
        if (visual.Specimen is not { } sample || sample.GetType() != typeof(Button) ||
            ProjectManagedToolboxBounds(owner, sample, visual.Size) is not { } bounds ||
            bounds.Width != visual.Image.Width || bounds.Height != visual.Image.Height)
        {
            return RectangleF.Empty;
        }

        return new(LayoutRounding.LogicalEdge(bounds.X, scale), LayoutRounding.LogicalEdge(bounds.Y, scale),
            LayoutRounding.LogicalEdge(bounds.Width, scale), LayoutRounding.LogicalEdge(bounds.Height, scale));
    }

    private static Rectangle? ProjectManagedToolboxBounds(Control owner, Control sample, SizeF size) => owner switch
    {
        StackPanel stack => stack.ProjectToolboxAppend(sample, size),
        GroupBox group => group.ProjectToolboxContent(sample, size),
        _ => null,
    };

    private ToolboxGroupBoxSite? ReadToolboxGroupBoxSite(DesignCatalog.ToolboxEntry entry, Control hit, PointF point,
        ToolboxGroupBoxSite? previous)
    {
        if (previous is { } current)
        {
            if (current.Point == point) { return current; }
            for (Control? parent = hit; parent is not null; parent = parent.Parent)
            {
                if (ReferenceEquals(parent, current.Owner)) { return current with { Point = point }; }
            }
        }
        return ReferenceEquals(entry.Table, Button.DesignInfo) && _catalog.ReadToolboxPreview(entry.Table) is null &&
            hit is GroupBox { HasExplicitSize: true } group && group.GetType() == typeof(GroupBox) && IsLiveAuthoringOwner(group)
            ? new(group, group.Attachment, point) : null;
    }

    private GroupBox? ReadLiveToolboxGroupBox(ToolboxGroupBoxSite site, Control hit) =>
        ReferenceEquals(site.Owner, hit) && site.Owner.Content is null && site.Owner.HasExplicitSize &&
        IsOwnedContentOwner(site.Owner, site.Attachment) ? site.Owner : null;

    private bool PlaceProjectedGroupBoxButton(ToolboxCard card, Control hit, PointF point, ToolboxDragVisual? visual,
        ToolboxGroupBoxSite site)
    {
        if (ReadLiveToolboxGroupBox(site, hit) is not { } group || visual?.Specimen is not Button sample ||
            !CanUseSpecimen(card) || !ReferenceEquals(card.Example?.Root, sample) ||
            !HasVisibleToolboxGroupBoxBounds(group, point, visual))
        {
            _status.Text = "Choose a vacant GroupBox content area that fits this Button.";
            return false;
        }

        var child = new Button { Size = visual.Size };
        CopyToolboxDisplayValues(card.Entry, sample, child);
        return PlaceInstance(group, _groupContentSlot, child, card.Entry.Table);
    }

    private static bool HasVisibleToolboxGroupBoxBounds(GroupBox group, PointF point, ToolboxDragVisual visual)
    {
        var bounds = ReadToolboxBounds(group, point, visual, useHotspot: false);
        return !bounds.IsEmpty && ToolboxImageIntersectsClip(bounds, WindowFrame.ClipOf(group), group.Surface!.Scale) &&
            visual.ImageAt(group) is not null;
    }

    private static bool ToolboxImageIntersectsClip(RectangleF bounds, Rectangle clip, float scale)
    {
        var image = Rectangle.FromLTRB(LayoutRounding.PhysicalEdge(bounds.Left, scale), LayoutRounding.PhysicalEdge(bounds.Top, scale),
            LayoutRounding.PhysicalEdge(bounds.Right, scale), LayoutRounding.PhysicalEdge(bounds.Bottom, scale));
        return image.IntersectsWith(clip);
    }

    private static PointF ToolboxPlacementPoint(ToolboxDragVisual visual, PointF point, bool useHotspot, float scale)
    {
        float x = LayoutRounding.PhysicalEdge(point.X, scale);
        float y = LayoutRounding.PhysicalEdge(point.Y, scale);
        if (useHotspot)
        {
            x -= LayoutRounding.PhysicalEdge(visual.Hotspot.X * visual.Size.Width / visual.Image.Width, scale);
            y -= LayoutRounding.PhysicalEdge(visual.Hotspot.Y * visual.Size.Height / visual.Image.Height, scale);
        }

        // Snap the pointer before subtracting the hotspot so the midpoint tie does not shift the image one pixel.
        return new PointF(x / scale, y / scale);
    }

    private bool PlaceProjectedToolboxControl(ToolboxCard card, Control hit, PointF point, ToolboxDragVisual? visual, bool useHotspot,
        ToolboxGroupBoxSite? groupBox)
    {
        if ((groupBox ?? ReadToolboxGroupBoxSite(card.Entry, hit, point, null)) is { } site)
        {
            return PlaceProjectedGroupBoxButton(card, hit, point, visual, site);
        }

        if (visual is null || ReadFloatingToolboxDestination(card.Entry, hit) is not { } owner ||
            card.Example is not { Root: { } sample } || sample.GetType() != card.Entry.Type ||
            ReadToolboxBounds(owner, point, visual, useHotspot).IsEmpty)
        {
            return PlaceTypeAt(card.Entry.Table, hit, point);
        }

        return PlaceTypeAt(card.Entry.Table, hit, ToolboxPlacementPoint(visual, point, useHotspot, owner.Surface!.Scale), child =>
        {
            CopyToolboxDisplayValues(card.Entry, sample, child);
            bool dockedBar = ReferenceEquals(card.Entry.Table, Toolbar.DesignInfo) || ReferenceEquals(card.Entry.Table, MenuBar.DesignInfo);
            if (dockedBar && _catalog.ReadToolboxPreview(card.Entry.Table) is null)
            {
                child.Dock = sample.Dock;
            }
            child.Size = visual.Size;
        });
    }

    private void CopyToolboxDisplayValues(DesignCatalog.ToolboxEntry entry, Control sample, Control child)
    {
        bool copyBackground = UsesToolboxBackground(entry.Table) && _catalog.ReadToolboxPreview(entry.Table) is null;
        for (var table = sample.Design; table is not null; table = table.BaseTable)
        {
            foreach (var member in table.Members)
            {
                bool copy = member.Name is nameof(Button.Text) or nameof(Button.Style) or nameof(Slider.Minimum) or
                    nameof(Slider.Maximum) or nameof(Slider.Value) or "Kind" ||
                    copyBackground && ReferenceEquals(table, Control.DesignInfo) && member.Name == nameof(Control.BackColor);
                if (copy && member is IDesignValue field && field.TryReadDeclared(sample, out var value))
                {
                    field.SetValue(child, value);
                }
            }
        }
    }

    private void SetToolboxImage(SelectionOverlay.ToolboxImageState? next)
    {
        if (_overlay.ToolboxImagePaint == next) { return; }
        var previous = _overlay.ToolboxImagePaint;
        _overlay.ToolboxImagePaint = next;
        if (!IsActive || _surface is not { } surface) { return; }
        if (previous is { } oldImage) { surface.DamageOverlay(oldImage.Damage); }
        if (next is { } image) { surface.DamageOverlay(image.Damage); }
    }
}
