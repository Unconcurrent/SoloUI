namespace SoloUI;

// This identity belongs to the native receiver's ordered input, even after its logical showing retires.
internal sealed class ReceiverKeyboardContext(WindowHost showing, bool isSnapshot = false)
{
    private ReceiverKeyboardContext? _next;

    internal WindowHost Showing { get; } = showing;

    internal bool IsSnapshot { get; } = isSnapshot;

    internal WindowHost Resolve()
    {
        if (_next is not { } context)
        {
            return Showing;
        }

        while (context._next is { } next)
        {
            context = next;
        }

        _next = context;
        return context.Showing;
    }

    internal void AdvanceTo(ReceiverKeyboardContext next)
    {
        if (!IsSnapshot) { _next ??= next; }
    }
}
