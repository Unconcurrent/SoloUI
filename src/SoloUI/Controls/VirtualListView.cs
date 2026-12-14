// Design: VirtualListView.
// Look: The look of its generated item controls, with ListView selection, hover and focus drawn behind and around each
//   item. SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
// Behaviour: Keyboard and selection as ListView; focus stays on the realized focused item while it scrolls out of
//   view.

namespace SoloUI.Controls;

/// <summary>Displays a vertically scrolling list of generated record controls.</summary>
public sealed class VirtualListView : VirtualItemsView
{
    internal override bool IgnoresOtherHoverState => HasOnlyStockUnderlay;

    private float? _itemHeight;
    internal long DesignItemHeightRevision { get; private set; }

    /// <summary>Gets the rich list declarations.</summary>
    public static new DesignTable<VirtualListView> DesignInfo { get; } =
        DesignTable.Extend<VirtualListView>(VirtualItemsView.DesignInfo, static () => new VirtualListView())
            .Value(nameof(ItemHeight), static view => view.ItemHeight, static (view, value) => view.ItemHeight = value,
                static (VirtualListView view, out float value) => (value = view.ItemHeight) == view._itemHeight,
                static view => view.ResetItemHeight(), CodeWriters.Number)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design { get; } = DesignInfo;

    /// <summary>Gets or sets the item height. Zero measures items starting from the theme row height.</summary>
    public float ItemHeight
    {
        get => _itemHeight ?? 0;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            if (!float.IsFinite(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
            SetItemHeight(value);
        }
    }

    /// <summary>Restores automatic item measurement.</summary>
    public void ResetItemHeight() => SetItemHeight(null);

    private void SetItemHeight(float? value)
    {
        if (Set(ref _itemHeight, value, Affects.Measure | Affects.Paint))
        {
            DesignItemHeightRevision++;
            GeometryChanged();
            Window?.ActiveDesignSurface?.VirtualSettingsChanged?.Invoke(this);
        }
    }

    private protected override (float Width, float Height, float Gap, bool Estimated) ItemGeometry(float width) =>
        (width, ItemHeight > 0 ? ItemHeight : Math.Max(1, RowHeight), 0, ItemHeight == 0);
}

