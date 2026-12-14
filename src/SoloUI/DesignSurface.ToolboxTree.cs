using SoloUI.Controls;

namespace SoloUI;

public sealed partial class DesignSurface
{
    internal ToolboxTreePaint? ToolboxTreePaint { get; private set; }

    internal void PresentToolboxTree(ToolboxTreePaint? next)
    {
        if (ToolboxTreePaint == next) { return; }
        var previous = ToolboxTreePaint;
        ToolboxTreePaint = next;
        if (previous is { } old) { DamageOverlay(old.Rows.Damage); }
        if (next is { } paint) { DamageOverlay(paint.Rows.Damage); }
    }
}
