namespace SoloUI.Platform.Windows;

// One native keyboard receiver can serve several logical popup and window editors.
internal struct WindowsImeSession<T> where T : class
{
    internal T? Recipient { get; private set; }
    internal T? Composition { get; private set; }

    internal void Attach(T recipient) => Recipient = recipient;

    internal void BeginComposition() => Composition = Recipient;

    internal T? EndComposition()
    {
        var previous = Composition;
        Composition = null;
        return previous;
    }

    internal T? Detach()
    {
        Recipient = null;
        return EndComposition();
    }
}
