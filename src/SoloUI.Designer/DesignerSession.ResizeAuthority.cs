using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private ResizeDecision ResolveResize(Control control)
    {
        var policy = ReadResizeOwner(control);
        var request = control.Size;
        var settled = control.DesignResizeSettledSize;
        var min = control.MinimumSize;
        var max = control.MaximumSize;
        var slot = control.ReadDesignResizeSlotLimits();
        return new(
            new(policy.Width, request.Width, settled.Width, min.Width, max.Width, slot.Width,
                policy.WidthEdges, policy.Preview, Track: false),
            new(policy.Height, request.Height, settled.Height, min.Height, max.Height, slot.Height,
                policy.HeightEdges, policy.Preview,
                Track: control.GetType() == typeof(ProgressBar)));
    }

    private ResizePolicy ReadResizeOwner(Control control)
    {
        if (control is Window) { return new(ResizeOwner.Window, ResizeOwner.Window); }
        if (control is Popup) { return new(ResizeOwner.Popup, ResizeOwner.Popup); }
        if (!IsActive || control.Parent is not { } parent || !IsLiveAuthoringOwner(control))
        {
            return new(ResizeOwner.Unavailable, ResizeOwner.Unavailable);
        }

        var registration = _catalog.FindLayoutProjection(_original, control, DesignLayoutOperation.Resize);
        var canProject = registration.Registration?.CanBind(_showing) == true;
        var owner = ReadLayoutResizeOwner(control, parent, canProject);
        if (owner.WidthEdges == Edges.None && owner.HeightEdges == Edges.None) { return owner; }
        if (registration.Claimed && !canProject) { return owner with { Preview = ResizePreview.Unavailable }; }
        return canProject || !control.RequiresApplicationResizeProjection
            ? owner : owner with { Preview = ResizePreview.Application };
    }

    private static ResizePolicy ReadLayoutResizeOwner(Control control, Control parent, bool registered)
    {
        if (parent is Window or Panel)
        {
            return control.Dock switch
            {
                Edges.None => new(ResizeOwner.Direct, ResizeOwner.Direct, Edges.Left | Edges.Right, Edges.Top | Edges.Bottom),
                Edges.Left => new(ResizeOwner.Direct, ResizeOwner.Dock, Edges.Right),
                Edges.Right => new(ResizeOwner.Direct, ResizeOwner.Dock, Edges.Left),
                Edges.Top => new(ResizeOwner.Dock, ResizeOwner.Direct, HeightEdges: Edges.Bottom),
                Edges.Bottom => new(ResizeOwner.Dock, ResizeOwner.Direct, HeightEdges: Edges.Top),
                _ => new(ResizeOwner.Fill, ResizeOwner.Fill),
            };
        }

        if (control.HasProjectedAlignedResizeSlot)
        {
            var slotOwner = control.HasProjectedToolbarResizeSlot ? ResizeOwner.ToolbarItem : ResizeOwner.Aligned;
            return new(slotOwner, slotOwner, Edges.Right, Edges.Bottom);
        }

        var owner = parent switch
        {
            Grid or IGridCell => ResizeOwner.Grid,
            StackPanel => ResizeOwner.Stack,
            SplitView or SplitPane => ResizeOwner.Split,
            ScrollView or ScrollViewport => ResizeOwner.Scroll,
            TabView or TabPage => ResizeOwner.Tab,
            GroupBox => ResizeOwner.Group,
            Menu or MenuBar or Toolbar or StatusBar or TitleBar => ResizeOwner.Strip,
            _ => ResizeOwner.Template,
        };
        if (owner == ResizeOwner.Template && registered)
        {
            return new(ResizeOwner.Registered, ResizeOwner.Registered, Edges.Right, Edges.Bottom);
        }
        return new(owner, owner);
    }

    private string? ReadResizeHelp(PointF point)
    {
        if (_placing is not null || _layout is not null || Selection is not { } selected ||
            _overlay.ResizeCornerAt(selected, point) == Edges.None) { return null; }

        var decision = ResolveResize(selected);
        return decision.Width.Describe("Width") + "\n" + decision.Height.Describe("Height");
    }

    private void RefreshResizeGrips()
    {
        var decision = Selection is { } selected ? ResolveResize(selected) : default;
        var edges = decision.Edges;
        foreach (var item in _group) { edges &= CanPosition(item) ? ResizeEdges(item) : Edges.None; }
        if (_overlay.ResizeEdges == edges && _overlay.ResizeCandidates == decision.Candidates) { return; }
        _overlay.ResizeEdges = edges;
        _overlay.ResizeCandidates = decision.Candidates;
        _surface?.InvalidateOverlay();
    }

    private void AddSemanticSizingReadout(object instance, bool hasLayout)
    {
        string? text = instance switch
        {
            TableColumn => "Width follows the column request and table budget. Drag the header divider or edit Width. " +
                "Height belongs to the table's header and rows.",
            TreeNode => "Width and height follow the tree's row layout. Resize the TreeView or change its row content.",
            _ => null,
        };
        if (text is null) { return; }
        var section = hasLayout ? _propertySections[nameof(PropertyGroup.Layout)] : CreateInspectorSection("Sizing");
        section.Controls.Add(new Label { Name = "InspectorSemanticResize", Text = text, Wrapping = Text.TextWrapping.Wrap });
    }

    private enum ResizeOwner
    {
        Direct, Aligned, Registered, Unavailable, Dock, Fill, Window, Popup, Grid, Stack, Split,
        Scroll, Tab, Group, Strip, ToolbarItem, Template,
    }

    private enum ResizePreview { Ready, Application, Unavailable }

    private readonly record struct ResizePolicy(ResizeOwner Width, ResizeOwner Height,
        Edges WidthEdges = Edges.None, Edges HeightEdges = Edges.None, ResizePreview Preview = ResizePreview.Ready);

    private readonly record struct ResizeDecision(ResizeAxis Width, ResizeAxis Height)
    {
        internal Edges Edges => Width.Edges | Height.Edges;
        internal Edges Candidates => Width.GuideEdges | Height.GuideEdges;
        internal bool UsesOwnerPosition => Width.UsesOwnerPosition || Height.UsesOwnerPosition;

        internal bool ChangesExtent(double horizontal, double vertical) =>
            Width.Allows(horizontal) || Height.Allows(vertical);
    }

    private readonly record struct ResizeAxis(ResizeOwner Owner, float Request, float Settled,
        float Minimum, float Maximum, float SlotLimit, Edges CandidateEdges, ResizePreview Preview, bool Track)
    {
        private float AuthoredLimit => Maximum > 0 ? Maximum : float.PositiveInfinity;
        private bool SlotWins => SlotLimit < AuthoredLimit && SlotLimit >= Minimum;
        private float Limit => Math.Max(Minimum, Math.Min(SlotLimit, AuthoredLimit));
        internal Edges Edges => Preview == ResizePreview.Ready && Limit > Minimum ? CandidateEdges : Edges.None;
        internal Edges GuideEdges => Owner == ResizeOwner.Fill ? Edges.Fill : CandidateEdges;
        internal bool UsesOwnerPosition => Owner is ResizeOwner.Aligned or ResizeOwner.Registered or ResizeOwner.ToolbarItem;

        internal float ClampExtent(float proposed) => Math.Clamp(proposed, Math.Max(1, Minimum), Math.Max(1, Limit));

        internal bool Allows(double growth) =>
            Edges != Edges.None && (growth > 0 && Settled < Limit || growth < 0 && Settled > Minimum);

        internal string Describe(string axis)
        {
            if (CandidateEdges != Edges.None && Preview != ResizePreview.Ready && Limit > Minimum)
            {
                string reason = Preview == ResizePreview.Application
                    ? "Application drawing or layout has no exact drag preview. Edit Size or register an exact resize projection."
                    : "No current exact drag preview. Repair the layout registration or edit Size.";
                return $"{axis} can be authored. {reason}";
            }
            string detail = Owner switch
            {
                ResizeOwner.Direct => DescribeDirect(),
                ResizeOwner.Aligned or ResizeOwner.Registered => DescribeDirect() + " The parent places this axis.",
                ResizeOwner.ToolbarItem => DescribeDirect() + " The toolbar can wrap content or move actions to its overflow menu.",
                ResizeOwner.Dock => "follows the docked slot on this axis. Change Dock or resize the parent.",
                ResizeOwner.Fill => "fills the remaining parent space. Change Dock from Fill or resize the parent.",
                ResizeOwner.Window => "follows the confirmed window size. Edit Size or resize the window frame.",
                ResizeOwner.Popup => "follows popup placement. Edit Size and reopen it to see the confirmed result.",
                ResizeOwner.Grid => "follows Grid tracks. Edit column widths, row heights or the cell span.",
                ResizeOwner.Stack => "follows the stack slot. Edit Size or change Cross alignment on the StackPanel.",
                ResizeOwner.Split => "follows the pane allocation. Move the split divider or change Splitter position.",
                ResizeOwner.Scroll => "follows the scroll layout. Edit the content Size or the ScrollView viewport and scroll mode.",
                ResizeOwner.Tab => "follows the tab body. Edit the page content Size or resize the TabView.",
                ResizeOwner.Group => "follows the group body. Edit the content Size or resize the GroupBox.",
                ResizeOwner.Strip => "follows the strip or menu. Resize the host or change the item's own size request.",
                ResizeOwner.Template => "comes from the parent layout or template. Change that owner's layout or template.",
                _ => "has no editable, visible layout here. Select its live instance.",
            };
            var text = axis + " " + detail;
            return Track ? text + FormattableString.Invariant(
                $" The stock track stays at most {ProgressBar.TrackHeight:0.##} units thick.") : text;
        }

        private string DescribeDirect()
        {
            if (SlotWins && Settled >= Limit)
            {
                var action = Edges == Edges.None ? "Resize the parent or change its layout."
                    : "Drag to shrink, or resize the parent to make room to grow.";
                return FormattableString.Invariant($"is at the parent slot's limit of {Limit:0.##}. ") + action;
            }

            if (Edges == Edges.None)
            {
                return FormattableString.Invariant(
                    $"is pinned at {Minimum:0.##} by its size limits. Change Minimum size or Maximum size in the Inspector.");
            }

            if (Settled <= Minimum && Minimum > 0)
            {
                return FormattableString.Invariant($"is at its minimum of {Minimum:0.##}. Drag to grow or lower Minimum size.");
            }

            if (Settled >= Limit)
            {
                return FormattableString.Invariant($"is at its maximum of {Limit:0.##}. Drag to shrink or raise Maximum size.");
            }

            return Request > 0 ? "uses its authored size. Drag or edit Size." : "is automatic. Drag to set it, or edit Size.";
        }
    }
}
