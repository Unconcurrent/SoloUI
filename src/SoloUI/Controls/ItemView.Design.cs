namespace SoloUI.Controls;

/// <content>The declared item-view properties and events.</content>
public abstract partial class ItemView
{
    /// <summary>Gets the metadata shared by painted item views.</summary>
    public static new DesignTable<ItemView> DesignInfo { get; } = DesignTable.Extend<ItemView>(Control.DesignInfo, null)
        .Value(nameof(SelectionMode), static view => view.SelectionMode, static (view, value) => view.SelectionMode = value,
            static (ItemView view, out SelectionMode value) => (value = view.SelectionMode) == view._selectionMode,
            static view => view.ResetSelectionMode(), static (_, value) => $"global::SoloUI.Controls.SelectionMode.{value}")
        .CodeOnly(nameof(VerticalScrollOffset), "The viewport follows live content and navigation.")
        .CodeOnly(nameof(ItemContextMenu), "Application code resolves a menu for each invoked item.")
        .CodeOnly(nameof(FocusedIndex), "The focused row follows the live binding and keyboard navigation.")
        .Event<EventArgs>(nameof(SelectionChanged), static (view, handler) => view.SelectionChanged += handler,
            static (view, handler) => view.SelectionChanged -= handler, isDefault: false)
        .Event<ItemEventArgs>(nameof(ItemActivated), static (view, handler) => view.ItemActivated += handler,
            static (view, handler) => view.ItemActivated -= handler, isDefault: true)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;
}
