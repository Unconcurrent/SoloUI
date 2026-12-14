using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private RegisteredStackPreview? _armedRegisteredStack;

    private StackPanel? ReadRegisteredStack(ToolboxCard card, Control hit) =>
        _catalog.ReadToolboxButtonPlacement(card.Entry.Table) is not null &&
        ReadFloatingToolboxDestination(card.Entry, hit) is StackPanel stack ? stack : null;

    private SelectionOverlay.ToolboxImageState? ReadRegisteredStackImage(
        ToolboxCard card, StackPanel owner, ref RegisteredStackPreview? preview)
    {
        if (preview is not null && !IsCurrentRegisteredStack(preview, card, owner))
        {
            DisposeRegisteredStack(ref preview);
        }
        preview ??= StageRegisteredStack(card, owner);
        if (preview is not { } staged) { return null; }
        float scale = owner.Surface!.Scale;
        var bounds = new RectangleF(staged.Bounds.X / scale, staged.Bounds.Y / scale,
            staged.Bounds.Width / scale, staged.Bounds.Height / scale);
        return new(staged.Image, bounds, staged.Clip, Rectangle.Intersect(staged.Clip, _overlay.Damage(bounds)), null, owner);
    }

    private RegisteredStackPreview? StageRegisteredStack(ToolboxCard card, StackPanel owner)
    {
        if (!owner.HasExplicitSize || owner.IsLayoutDirty || owner.IsMeasureDirty || owner.Surface is not { } surface ||
            _catalog.ReadToolboxButtonPlacement(card.Entry.Table) is not { } placement) { return null; }

        Button? probe = null;
        try
        {
            probe = CreateRegisteredStackButton(card.Entry, placement, specimen: true);
            var bounds = owner.ProjectToolboxAppend(probe, placement.Size);
            var clip = WindowFrame.ClipOf(owner);
            if (bounds is not { Width: > 0, Height: > 0 } row || !clip.Contains(row)) { return null; }
            var offer = owner.ReadToolboxAppendOffer();
            if (RenderRegisteredStackButton(owner, probe, offer, row, surface.Scale) is not { } image) { return null; }
            var preview = new RegisteredStackPreview(card.Entry, owner, owner.Attachment, owner.PublicChildrenRevision, probe,
                image, row, clip, offer, owner.EffectiveTheme, owner.Font, owner.ForeColor, _showing.Frame.PaintVersion);
            probe = null;
            return preview;
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            _status.Text = failure.Message;
            return null;
        }
        finally { probe?.Dispose(); }
    }

    private SoloUI.Drawing.Bitmap? RenderRegisteredStackButton(StackPanel owner, Button probe, SizeF offer, Rectangle row, float scale)
    {
        using var window = new Window { Theme = owner.EffectiveTheme };
        var root = window.OwnSurface;
        var host = new WindowHost(_showing.Application, root, window: null) { ProvisionalScale = scale };
        root.Host = host;
        try
        {
            window.Controls.Add(probe);
            using var appearance = new Control.ToolboxAppearanceScope(probe, owner);
            var margin = probe.Margin;
            var desired = probe.Measure(offer);
            var size = probe.Size;
            if (desired != new SizeF(LayoutRounding.CeilingSize(size.Width, scale) + margin.Horizontal,
                LayoutRounding.CeilingSize(size.Height, scale) + margin.Vertical)) { return null; }
            probe.ArrangeAligned(new RectangleF(-margin.Left, -margin.Top,
                (row.Width / scale) + margin.Horizontal, (row.Height / scale) + margin.Vertical), Alignment.Start, Alignment.Start);
            if (probe.PhysicalBounds.Size != row.Size) { return null; }
            return host.Frame.RenderStagedToolboxButton(probe, owner);
        }
        finally
        {
            _ = window.Controls.Remove(probe);
            root.Host = null;
            host.Frame.Dispose();
        }
    }

    private Button CreateRegisteredStackButton(DesignCatalog.ToolboxEntry entry, DesignCatalog.ToolboxButtonPlacement placement,
        bool specimen = false)
    {
        var instance = specimen ? placement.CreateSpecimen() : entry.Table.CreateInstance();
        if (instance is not Button button || button.GetType() != entry.Type || button.Design != entry.Table ||
            button.Parent is not null || button.Window is not null || button.Attachment != 0 ||
            !button.IsStockDesignButton() || !button.HasOrdinaryStagedButtonLifetime())
        {
            throw new InvalidOperationException("The registered factory must return one fresh button with ordinary layout and paint.");
        }
        try
        {
            VerifyToolboxFactory(entry.Table, button);
            ((IDesignValue)DesignCatalog.ToolboxButtonText).SetValue(button, placement.Text);
            ((IDesignValue)DesignCatalog.ToolboxButtonSize).SetValue(button, placement.Size);
            if (button.Text != placement.Text || button.Size != placement.Size)
            {
                throw new InvalidOperationException("The registered button did not retain its checked caption and size.");
            }
            VerifyToolboxFactory(entry.Table, button);
            return button;
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            if (button.Parent is null && button.Attachment == 0) { button.Dispose(); }
            throw;
        }
    }

    private static bool IsCurrentRegisteredStack(RegisteredStackPreview preview, ToolboxCard card, StackPanel owner) =>
        preview.Owner == owner && preview.Entry == card.Entry && preview.Attachment == owner.Attachment &&
        preview.Revision == owner.PublicChildrenRevision && preview.Clip == WindowFrame.ClipOf(owner) &&
        preview.Offer == owner.ReadToolboxAppendOffer() && preview.Theme == owner.EffectiveTheme && preview.Font == owner.Font &&
        preview.ForeColor == owner.ForeColor && owner.ProjectToolboxAppend(preview.Probe, preview.Probe.Size) == preview.Bounds;

    private bool PlaceRegisteredStackButton(ToolboxCard card, StackPanel owner, RegisteredStackPreview? preview)
    {
        if (preview is null || !IsCurrentRegisteredStack(preview, card, owner) ||
            _showing.Frame.PresentedPaintVersion <= preview.PaintVersion ||
            _catalog.ReadToolboxButtonPlacement(card.Entry.Table) is not { } placement ||
            FirstVacantContent(owner, owner.Design, card.Entry.Type) is not IDesignItems member)
        {
            _status.Text = "Choose a fixed stack with room to display the registered button.";
            return false;
        }
        var table = card.Entry.Table;
        Button? child = null;
        List<DesignDeclaration> initial = [];
        int stagedRevision = 0;
        try
        {
            child = CreateRegisteredStackButton(card.Entry, placement);
            ReadOwnedReplacementDeclarations(child, table, initial);
            using var factoryImage = RenderRegisteredStackButton(owner, child, preview.Offer, preview.Bounds, owner.Surface!.Scale);
            stagedRevision = child.ParentRevision;
            if (factoryImage is null || !factoryImage.Pixels.SequenceEqual(preview.Image.Pixels) ||
                !IsCurrentRegisteredStack(preview, card, owner) || !MatchesToolboxDeclarations(child, table, initial) ||
                !MatchesRegisteredSpecimenDeclarations(preview.Probe, table, initial))
            {
                throw new InvalidOperationException("The registered factory did not match the destination specimen.");
            }
            if (TryInsert(owner, (DesignMember)member, child, out var refusal) is not { } position)
            {
                throw new InvalidOperationException(refusal?.Message ?? "The stack did not retain the registered button.");
            }
            _showing.Frame.SettleCurrentLayout(_showing.Root);
            VerifySettledRegisteredStack(preview, owner, child, initial);
            PublishPlacedInstance(position, child, table);
            return true;
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            if (child is not null) { RefuseRegisteredStackButton(preview, owner, child, initial, stagedRevision); }
            if (IsActive) { _status.Text = failure.Message; }
            return false;
        }
    }

    private static bool MatchesRegisteredSpecimenDeclarations(Button specimen, DesignTable table, List<DesignDeclaration> initial)
    {
        List<DesignDeclaration> declarations = [];
        ReadOwnedReplacementDeclarations(specimen, table, declarations);
        return declarations.Select(static property => (property.Member, property.Value))
            .SequenceEqual(initial.Select(static property => (property.Member, property.Value)));
    }

    private void VerifySettledRegisteredStack(RegisteredStackPreview preview, StackPanel owner, Button child,
        List<DesignDeclaration> initial)
    {
        if (!IsActive || !IsLiveAuthoringOwner(owner) || owner.Attachment != preview.Attachment ||
            owner.PublicChildrenRevision != unchecked(preview.Revision + 1) || owner.Controls[^1] != child ||
            child.PhysicalBounds != preview.Bounds || WindowFrame.ClipOf(child) != preview.Bounds ||
            !MatchesToolboxDeclarations(child, preview.Entry.Table, initial))
        {
            throw new InvalidOperationException("The registered button did not settle in its proposed row.");
        }
        VerifyToolboxFactory(preview.Entry.Table, child);
        using var settled = _showing.Frame.RenderToolboxSpecimen(child, preview.Bounds);
        if (settled is null || !settled.Pixels.SequenceEqual(preview.Image.Pixels))
        {
            throw new InvalidOperationException("The registered button did not match its destination preview.");
        }
    }

    private static void RefuseRegisteredStackButton(RegisteredStackPreview preview, StackPanel owner, Button child,
        List<DesignDeclaration> initial, int stagedRevision)
    {
        if (child.IsDisposingOrDisposed || child.ToolTip is not null || child.ContextMenu is not null ||
            !MatchesToolboxDeclarations(child, preview.Entry.Table, initial)) { return; }
        if (owner.Attachment == preview.Attachment && child.Parent == owner && child.ParentRevision == stagedRevision + 1)
        {
            _ = owner.Controls.Remove(child);
        }
        if (child.Parent is null && child.Window is null &&
            (child.ParentRevision == stagedRevision || child.ParentRevision == stagedRevision + 2)) { child.Dispose(); }
    }

    private static void DisposeRegisteredStack(ref RegisteredStackPreview? preview)
    {
        preview?.Dispose();
        preview = null;
    }

    private sealed record RegisteredStackPreview(DesignCatalog.ToolboxEntry Entry, StackPanel Owner, int Attachment, int Revision,
        Button Probe, SoloUI.Drawing.Bitmap Image, Rectangle Bounds, Rectangle Clip, SizeF Offer, Theme Theme,
        SoloUI.Text.Font Font, Color ForeColor, ulong PaintVersion) : IDisposable
    {
        public void Dispose()
        {
            Image.Dispose();
            Probe.Dispose();
        }
    }
}
