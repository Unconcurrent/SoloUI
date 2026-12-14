using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private readonly SearchBox _toolboxSearch = new()
    {
        Name = "ToolboxSearch",
        Placeholder = "Find a component",
        HorizontalAlignment = Alignment.Stretch,
        Dock = Edges.Top,
    };
    private readonly Label _toolboxStatus = new() { Dock = Edges.Bottom };
    private readonly List<ToolboxCard> _toolboxCards = [];
    private ToolboxViewport? _toolboxViewport;
    private DesignCatalog.ToolboxEntry[] _filteredToolbox = [];
    private DesignCatalog.ToolboxEntry? _toolboxChoice;
    private DesignTable? _placing;
    private ToolboxCard? _placementCard;
    private ToolboxDragVisual? _armedToolboxVisual;

    private Window BuildToolboxWindow()
    {
        var view = new ToolboxViewport(this) { Dock = Edges.Fill, Content = BuildToolboxGrid() };
        _toolboxViewport = view;
        view.ScrollOffsetChanged += (_, _) => { ObserveToolboxViewport(view); return default; };
        _toolboxSearch.TextChanged += (_, _) => { RefreshToolboxFilter(); return default; };
        RefreshToolboxFilter();
        return new Window
        {
            Title = "Component toolbox",
            Size = new SizeF(380, 560),
            Padding = new Thickness(12),
            Controls = [_toolboxSearch, _toolboxStatus, view],
        };
    }

    private void RefreshToolboxFilter()
    {
        string query = _toolboxSearch.Text.Trim();
        _ = CancelToolboxPlacement();
        _filteredToolbox = _catalog.Toolbox.Where(entry => entry.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (_toolboxChoice is not { } choice || !IsFilteredToolboxEntry(choice))
        {
            _toolboxChoice = _filteredToolbox.FirstOrDefault();
        }
        foreach (var card in _toolboxCards) { card.Cell.Visible = IsFilteredToolboxEntry(card.Entry); }
        if (_toolboxViewport is { } view) { ObserveToolboxViewport(view); }
        if (IsActive && _surface is not null) { RefreshOwnedContentCommand(); }
    }

    private bool IsFilteredToolboxEntry(DesignCatalog.ToolboxEntry entry) =>
        Array.Exists(_filteredToolbox, candidate => ReferenceEquals(candidate, entry));

    private DesignCatalog.ToolboxEntry? ReadToolboxChoice() => _toolboxChoice;

    private void BeginToolboxPlacement(ToolboxCard card)
    {
        if (!CanUseSpecimen(card)) { return; }
        StopHeldViewportBar();
        StopSplitDivider();
        ClearRevealNavigation();
        _ = CancelToolboxPlacement();
        SelectToolboxEntry(card.Entry);
        _placementCard = card;
        _placing = card.Entry.Table;
        if (card.HasRenderedSpecimen && card.Example is { Root: { } root })
        {
            _armedToolboxVisual = ToolboxDragVisual.Capture(root, root.WindowOrigin, PointF.Empty);
        }
        if (_surface is { } surface) { surface.ToolboxPointerLeft = HideArmedToolboxProjection; }
        UpdateToolboxCursors(Cursor.Crosshair);
        SetToolboxStatus($"Place {card.Entry.DisplayName} in the original window.");
    }

    private void PlaceFromKeyboard()
    {
        if (_placing is null || _surface is null || _placementCard is not { } card) { return; }
        if (IsGridCellEntry(card.Entry)) { PlaceGridCellFromKeyboard(card); return; }
        if (!card.Entry.IsControl)
        {
            _ = CancelToolboxPlacement();
            PlaceModel(card.Entry);
            if (IsActive) { _toolboxStatus.Text = _status.Text; }
            return;
        }
        var target = Selection is { } selected && SelectionOverlay.IsOnPreview(_original, selected) ? selected : _original;
        var bounds = SelectionOverlay.WindowBounds(target);
        _ = PlaceAt(target, new PointF(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2), keyboard: true);
    }

    private bool CancelToolboxPlacement()
    {
        bool hadPlacement = _placing is not null || _toolboxPress is not null;
        _placing = null;
        _placementCard = null;
        ClearArmedToolboxVisual();
        if (_toolboxPress is { } press) { RetireToolboxPress(press); }
        ClearSemanticToolboxCue();
        ClearPopupSubmenuCue();
        UpdateToolboxCursors(null);
        if (_surface?.CancelToolboxDrag() != true && !hadPlacement) { return false; }
        SetToolboxStatus(string.Empty);
        return true;
    }

    private void UpdateToolboxCursors(Cursor? cursor)
    {
        _original.OwnSurface.Router.SetToolboxCursor(cursor);
        _toolboxWindow?.OwnSurface.Router.SetToolboxCursor(cursor);
    }

    private void SetToolboxStatus(string text)
    {
        _status.Text = text;
        _toolboxStatus.Text = text;
    }
}
