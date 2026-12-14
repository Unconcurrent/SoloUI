using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private bool _toolboxReconcilePosted;

    private sealed class ToolboxViewport(DesignerSession session) : ScrollView
    {
        protected override void ArrangeCore(SizeF size)
        {
            base.ArrangeCore(size);
            session.ObserveToolboxViewport(this, settled: true);
        }
    }

    private bool IsInToolboxViewport(Control control)
    {
        if (_toolboxViewport?.Content is not { Parent: ScrollViewport viewport } content ||
            !viewport.Scroller.HasGeometry || !control.IsVisibleInTree ||
            control.PhysicalBounds is not { Width: > 0, Height: > 0 } bounds)
        {
            return false;
        }

        // A wheel event updates the scroll position before layout translates the old control bounds.
        Int128 top = (Int128)control.LayoutPhysicalOrigin.Y - content.LayoutPhysicalOrigin.Y +
            viewport.LayoutPhysicalOrigin.Y - viewport.Scroller.PixelY;
        var clip = viewport.PhysicalBounds;
        return clip.Width > 0 && clip.Height > 0 && top < clip.Bottom && top + bounds.Height > clip.Top;
    }

    private void ObserveToolboxViewport(ToolboxViewport view, bool settled = false)
    {
        if (!IsActive || view.Surface?.Host is not { IsRetiring: false } host || _toolboxWindow.Host != host) { return; }
        bool changed = false;
        foreach (var card in _toolboxCards)
        {
            bool presented = (settled || card.Presented) && IsInToolboxViewport(card);
            if (presented == card.Presented) { continue; }
            card.Presented = presented;
            if (presented) { card.Visit++; }
            changed = true;
        }

        if (_placementCard is { } cardInUse && !CanUseSpecimen(cardInUse))
        {
            CancelToolboxPlacement();
        }
        if (_toolboxPress is { } press && !IsToolboxPressLive(press))
        {
            RetireToolboxPress(press);
            _surface?.CancelToolboxDrag();
        }
        if (!changed || _toolboxReconcilePosted || Application.Current is not { } app) { return; }
        _toolboxReconcilePosted = true;
        app.Dispatcher.Post(ReconcileToolboxExamples);
    }

    private void ReconcileToolboxExamples()
    {
        _toolboxReconcilePosted = false;
        if (!IsActive || _toolboxWindow.Host is not { IsRetiring: false } host) { return; }
        foreach (var card in _toolboxCards)
        {
            if (card.Example is not null && (!card.Presented || card.MountedVisit != card.Visit))
            {
                RetireToolboxExample(card);
            }
        }
        foreach (var card in _toolboxCards)
        {
            if (card.AttemptedVisit != card.Visit && IsToolboxVisitLive(card, host, card.Visit))
            {
                RealizeToolboxExample(card, host);
            }
        }
    }

    private bool IsToolboxVisitLive(ToolboxCard card, WindowHost host, int visit) =>
        IsActive && _toolboxWindow.Host == host && !host.IsRetiring && card.Surface?.Host == host &&
        card.Presented && card.Visit == visit && IsInToolboxViewport(card);

    private void ChangeToolboxTry(ToolboxCard card)
    {
        CancelToolboxPlacement();
        int visit = card.Visit;
        if (card.CreateTry is null || card.Surface?.Host is not { } host ||
            !IsToolboxVisitLive(card, host, visit)) { return; }

        _toolboxStatus.Text = string.Empty;
        // The authored specimen and the example have separate lifetimes and share only the fixed card slot.
        RetireToolboxExample(card, preserveTry: true);
        if (IsToolboxVisitLive(card, host, visit)) { RealizeToolboxExample(card, host); }
    }

    private void RealizeToolboxExample(ToolboxCard card, WindowHost host)
    {
        int visit = card.AttemptedVisit = card.Visit;
        try
        {
            var create = card.TryInput?.Checked == true && card.CreateTry is { } tryExample ? tryExample : card.Create;
            var example = create();
            if (example is null or Popup or Window ||
                ReadToolboxOwnership(example, admitted: null, window: null) is not { } controls ||
                example.Parent is not null || example.Window is not null || example.Attachment != 0)
            {
                ReportToolboxExampleRefusal(card, host, visit);
                return;
            }
            if (!IsToolboxVisitLive(card, host, visit))
            {
                DisposeToolboxExample(example);
                return;
            }
            card.Example = new(example, controls, Attachment: 1);
            card.MountedVisit = visit;
            card.PreviewSlot.Controls.Add(example);
            ValidateMountedToolboxExample(card, host, visit);
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            RetireToolboxExample(card);
            ReportToolboxExampleRefusal(card, host, visit);
        }
    }

    private void ValidateMountedToolboxExample(ToolboxCard card, WindowHost host, int visit)
    {
        if (card.Example is not { } example) { return; }
        var controls = ReadToolboxOwnership(example.Root, example.Controls, _toolboxWindow);
        if (controls is not null && IsToolboxVisitLive(card, host, visit) && ReferenceEquals(card.Example, example) &&
            example.Root.Parent == card.PreviewSlot && example.Root.Attachment == example.Attachment)
        {
            card.Example = example with { Controls = controls };
            card.HasRenderedSpecimen = card.HasRecipe;
            if (card.TryInput is { } tryInput)
            {
                tryInput.Visible = card.HasRenderedSpecimen &&
                    (card.CreateTry is not null || _catalog.ReadToolboxButtonPlacement(card.Entry.Table) is null &&
                        controls.Any(control => control.Focusable || control is ScrollView or Chart));
            }
            return;
        }
        RetireToolboxExample(card);
        ReportToolboxExampleRefusal(card, host, visit);
    }

    private void ReportToolboxExampleRefusal(ToolboxCard card, WindowHost host, int visit)
    {
        if (!IsToolboxVisitLive(card, host, visit)) { return; }
        var label = new Label { Text = "Preview unavailable" };
        card.Example = new(label, new(ReferenceEqualityComparer.Instance) { label }, Attachment: 1);
        card.MountedVisit = visit;
        card.PreviewSlot.Controls.Add(label);
    }

    private void RetireToolboxExamples()
    {
        foreach (var card in _toolboxCards) { RetireToolboxExample(card); }
    }

    private void RetireToolboxExample(ToolboxCard card, bool preserveTry = false)
    {
        var example = card.Example;
        card.Example = null;
        card.HasRenderedSpecimen = false;
        if (example is null) { return; }
        if (!preserveTry && card.TryInput is { IsDisposingOrDisposed: false } tryInput)
        {
            tryInput.Checked = false;
            tryInput.Text = "Try";
        }
        if (!preserveTry && !card.PreviewSlot.Specimen.IsDisposingOrDisposed) { card.PreviewSlot.Specimen.Visible = true; }
        if (example.Root.Parent != card.PreviewSlot) { return; }
        var root = example.Root;
        if (IsActive)
        {
            for (var focus = _toolboxWindow.FocusedControl; focus is not null; focus = focus.Parent)
            {
                if (focus != root) { continue; }
                _ = _toolboxSearch.Focus();
                break;
            }
        }
        if (root.Parent != card.PreviewSlot) { return; }

        int attachment = root.Attachment;
        int detachedAttachment = root.Window is null ? attachment : unchecked(attachment + 1);
        var controls = ReadToolboxOwnership(root, example.Controls, _toolboxWindow);
        if (root.Parent != card.PreviewSlot) { return; }
        if (root.Attachment != attachment || attachment != example.Attachment) { controls = null; }
        try { card.PreviewSlot.Controls.Remove(root); }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            if (IsActive) { _toolboxStatus.Text = failure.Message; }
        }

        // Detach callbacks can rehome a control or put a new owned object into the detached root.
        if (controls is not null && ReadToolboxOwnership(root, controls, window: null) is not null &&
            root.Parent is null && root.Window is null && root.Attachment == detachedAttachment)
        {
            DisposeToolboxExample(root);
        }
    }

    private void DisposeToolboxExample(Control example)
    {
        try { example.Dispose(); }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            if (IsActive) { _toolboxStatus.Text = failure.Message; }
        }
    }
}
