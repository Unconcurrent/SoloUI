// Design: VirtualGridView.
// Look: Tiles in rows with ItemGap between them in both directions; a selected tile has a Selection underlay and a
//   leading marker above item content. Grid keyboard focus has an inset Ring outline. SPECIFICATION.md wins
//   on any conflict; sizes are logical units, colours
//   are theme roles.
// Behaviour: Arrow keys move by tile in two dimensions, Home and End to the first and last tile; selection as
//   ListView.

using System.Drawing;
using SoloUI.Visuals;

namespace SoloUI.Controls;

/// <summary>Displays generated record controls in vertically scrolling rows of tiles.</summary>
public sealed partial class VirtualGridView : VirtualItemsView
{
    private readonly PreparedRectangles _tileIndicators;
    private SizeF? _itemSize;
    private float? _itemGap;

    internal int ItemSizeRevision { get; private set; }
    internal int ItemGapRevision { get; private set; }
    private Action? _itemRequestChanged;

    internal event Action ItemRequestChanged
    {
        add => _itemRequestChanged += value;
        remove => _itemRequestChanged -= value;
    }

    /// <summary>Creates a grid of generated tiles.</summary>
    public VirtualGridView() : base(focusOutline: false)
    {
        _tileIndicators = new(PrepareTileIndicators);
        Composition.Add(_tileIndicators, CompositionLayer.Overlay);
    }

    internal bool HasStockGridOverlays => HasStockGeneratedVisuals(_tileIndicators);

    /// <summary>Gets the rich grid declarations.</summary>
    public static new DesignTable<VirtualGridView> DesignInfo { get; } =
        DesignTable.Extend<VirtualGridView>(VirtualItemsView.DesignInfo, static () => new VirtualGridView())
            .Value(nameof(ItemSize), static view => view.ItemSize, static (view, value) => view.ItemSize = value,
                static (VirtualGridView view, out SizeF value) => (value = view.ItemSize) == view._itemSize,
                static view => view.ResetItemSize(), CodeWriters.Size)
            .Value(nameof(ItemGap), static view => view.ItemGap, static (view, value) => view.ItemGap = value,
                static (VirtualGridView view, out float value) => (value = view.ItemGap) == view._itemGap,
                static view => view.ResetItemGap(), CodeWriters.Number)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design { get; } = DesignInfo;

    /// <summary>Gets or sets the tile size. The default is 120 by 80 logical units.</summary>
    public SizeF ItemSize
    {
        get => _itemSize ?? new(120, 80);
        set
        {
            if (!float.IsFinite(value.Width) || !float.IsFinite(value.Height) || value.Width < 1 || value.Height < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            SetItemSize(value);
        }
    }

    /// <summary>Gets or sets the separation between tiles. The default is 8 logical units.</summary>
    public float ItemGap
    {
        get => _itemGap ?? 8;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            if (!float.IsFinite(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
            SetItemGap(value);
        }
    }

    /// <summary>Restores the default tile size.</summary>
    public void ResetItemSize() => SetItemSize(null);

    /// <summary>Restores the default tile gap.</summary>
    public void ResetItemGap() => SetItemGap(null);

    private void SetItemSize(SizeF? value)
    {
        if (!Set(ref _itemSize, value, Affects.Measure | Affects.Paint)) { return; }
        ItemSizeRevision++;
        GeometryChanged();
        _itemRequestChanged?.Invoke();
    }

    private void SetItemGap(float? value)
    {
        if (!Set(ref _itemGap, value, Affects.Measure | Affects.Paint)) { return; }
        ItemGapRevision++;
        GeometryChanged();
        _itemRequestChanged?.Invoke();
    }

    private protected override (float Width, float Height, float Gap, bool Estimated) ItemGeometry(float width) =>
        (Math.Min(width, ItemSize.Width), ItemSize.Height, ItemGap, false);
}

