namespace SoloUI.Platform.X11;

internal readonly record struct X11ImeAttempt(uint Window, int Generation, int Revision)
{
    internal bool Matches(uint window, int generation, int revision) =>
        Window == window && Generation == generation && Revision == revision;
}

internal readonly record struct X11ImePendingKey(X11ImeCoreKey Native, KeyInput Input, X11KeyboardModifiers Modifiers,
    int Generation, int Revision, TextInputDeliverySequence? Delivery = null);

internal sealed class X11ImePendingKeys
{
    private const int _limit = 128;
    private readonly Queue<X11ImePendingKey> _keys = new(_limit);
    private readonly bool[] _fallbackDown = new bool[256];

    internal bool HasKeys => _keys.Count != 0;

    internal bool CanAbandonHandshake(bool alreadyForwarded) => HasKeys && !alreadyForwarded;

    internal bool Enqueue(in X11ImePendingKey key)
    {
        if (_keys.Count == _limit) { return false; }
        _keys.Enqueue(key);
        return true;
    }

    internal bool TryTake(uint window, int generation, int revision, out X11ImePendingKey key,
        TextInputDeliverySequence? delivery = null)
    {
        while (_keys.TryDequeue(out key))
        {
            if (key.Native.Window == window && key.Generation == generation &&
                (key.Delivery is null ? key.Revision == revision
                    : delivery is { Retired: false } && ReferenceEquals(key.Delivery, delivery)))
            {
                return true;
            }
        }
        return false;
    }

    internal void SettleUnsent(in X11ImeAttempt current, TextInputDeliverySequence? delivery,
        Action<X11ImePendingKey> fallback, Action? end = null)
    {
        end?.Invoke();
        while (TryTake(current.Window, current.Generation, current.Revision, out var key, delivery))
        {
            if (AcceptFallback(key)) { fallback(key); }
        }
    }

    internal bool AcceptFallback(in X11ImePendingKey key)
    {
        ref bool held = ref _fallbackDown[key.Native.KeyCode];
        if (key.Input.IsDown && !key.Input.IsRepeat)
        {
            held = true;
            return true;
        }
        if (!held) { return false; }
        held = key.Input.IsDown;
        return true;
    }

    internal void Retire()
    {
        _keys.Clear();
        _fallbackDown.AsSpan().Clear();
    }
}
