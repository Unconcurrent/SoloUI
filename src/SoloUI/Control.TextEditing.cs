using SoloUI.Text;

namespace SoloUI;

public abstract partial class Control
{
    internal TextEditingBehavior? TextEditing { get; private set; }

    internal void AttachTextEditing(TextEditingBehavior behavior)
    {
        ThrowIfTerminal();
        ArgumentNullException.ThrowIfNull(behavior);
        ObjectDisposedException.ThrowIf(behavior.IsReleased, behavior);
        if (behavior.Owner != this) { throw new ArgumentException("The text behavior belongs to another control.", nameof(behavior)); }
        if (TextEditing is not null) { throw new InvalidOperationException("The control already has a text behavior."); }
        TextEditing = behavior;
    }
}
