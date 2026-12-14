using SoloUI.Controls;

namespace SoloUI.ComponentShowcase.Pages;

internal static class ItemMenuExample
{
    internal static void Use(ItemView view, ContextMenu menu)
    {
        var composition = view.CompositionIfAny ?? throw new InvalidOperationException("The example view has no composition.");
        composition.Add(new MenuOwner(menu), CompositionLayer.Content);
        view.ItemContextMenu = _ => menu;
    }

    private sealed class MenuOwner(ContextMenu menu) : ControlPart
    {
        protected override void Dispose(bool disposing)
        {
            try { if (disposing) { menu.Dispose(); } }
            finally { base.Dispose(disposing); }
        }
    }
}
