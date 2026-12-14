using System.Drawing;
using SoloUI.Input;
using SoloUI.Inspection;

namespace SoloUI.Platform.Headless;

internal abstract partial class HeadlessSurface : IInspectorSurface, IInspectorInput
{
    InspectorBounds? IInspectorSurface.InspectorPageBounds => null;
    IReadOnlyList<Rectangle>? IInspectorSurface.InspectorDamage => LastChangedDamage;

    void IInspectorInput.InjectInspectorPointer(PointerInputKind kind, PointF position, PointerButton button)
    {
        switch (kind)
        {
            case PointerInputKind.Move: MovePointer(position); break;
            case PointerInputKind.Down: PressPointer(button, position); break;
            case PointerInputKind.Up: ReleasePointer(button, position); break;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    void IInspectorInput.InjectInspectorKey(Key key, bool down, KeyModifiers modifiers)
    {
        Modifiers = modifiers;
        if (down) { PressKey(key); } else { ReleaseKey(key); }
    }

    bool IInspectorInput.InjectInspectorText(string committed, string composition, int before, int after)
    {
        if (!TextInput.Enabled) { return false; }
        ChangeText(new(before, after, composition.Length, composition.Length, TextInput.Revision), committed, composition);
        return true;
    }
}
