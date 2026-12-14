using System.Drawing;
using SoloUI.Input;
using SoloUI.Inspection;

namespace SoloUI.Platform;

internal interface IInspectorSurface
{
    InspectorBounds? InspectorPageBounds { get; }
    IReadOnlyList<Rectangle>? InspectorDamage { get; }
}

internal interface IInspectorInput
{
    void InjectInspectorPointer(PointerInputKind kind, PointF position, PointerButton button);
    void InjectInspectorKey(Key key, bool down, KeyModifiers modifiers);
    bool InjectInspectorText(string committed, string composition, int before, int after);
}
