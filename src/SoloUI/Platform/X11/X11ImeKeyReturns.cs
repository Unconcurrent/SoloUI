namespace SoloUI.Platform.X11;

// The short sequence is copied through the native event. Key, direction, time and window
// also match before the saved XI2 event and its authority can be delivered once.
internal sealed class X11ImeKeyReturns
{
    private const int _capacity = 128;
    private readonly Slot[] _pending = new Slot[_capacity];
    private readonly long[] _physicalPresses = new long[256];
    private readonly ReturnedKey[] _returned = new ReturnedKey[256];
    private int _nextSlot;
    private long _arrival;

    internal X11ImeKeyStamp Reserve(byte key, bool down, uint time, uint window, KeyInput input, int revision,
        X11KeyboardModifiers modifiers = default, TextInputDeliverySequence? delivery = null)
    {
        long arrival = ++_arrival;
        if (down && !input.IsRepeat) { _physicalPresses[key] = arrival; }
        long press = _physicalPresses[key];
        if (!down) { _physicalPresses[key] = 0; }
        var stamp = new X11ImeKeyStamp(unchecked((ushort)arrival), key, down, time, window);
        _pending[_nextSlot] = new(stamp, input, revision, modifiers, arrival, press, delivery);
        _nextSlot = (_nextSlot + 1) % _pending.Length;
        return stamp;
    }

    internal void Forget(in X11ImeKeyStamp stamp)
    {
        for (int index = 0; index < _pending.Length; index++)
        {
            if (_pending[index].Arrival != 0 && _pending[index].Stamp == stamp) { _pending[index] = default; return; }
        }
    }

    internal bool TryReturn(in X11ImeKeyStamp stamp, int revision, out KeyInput input) =>
        TryReturn(stamp, revision, out input, out _);

    internal bool TryReturn(in X11ImeKeyStamp stamp, int revision, out KeyInput input, out X11KeyboardModifiers modifiers,
        TextInputDeliverySequence? delivery = null)
    {
        modifiers = default;
        input = default;
        for (int index = 0; index < _pending.Length; index++)
        {
            ref var slot = ref _pending[index];
            if (slot.Arrival == 0 || slot.Stamp != stamp) { continue; }
            var found = slot;
            slot = default;
            ref var returned = ref _returned[stamp.Key];
            bool sameRevision = found.Revision == revision || delivery is not null && ReferenceEquals(delivery, found.Delivery);
            if (!sameRevision || found.Press == 0 || found.Arrival <= returned.Arrival)
            {
                return false;
            }

            bool initialDown = found.Input.IsDown && !found.Input.IsRepeat;
            if (!initialDown && returned.Press != found.Press)
            {
                returned = new(found.Arrival, returned.Press);
                return false;
            }
            returned = new(found.Arrival, found.Input.IsDown ? found.Press : 0);
            input = found.Input;
            modifiers = found.Modifiers;
            return true;
        }
        return false;
    }

    internal void Retire()
    {
        _pending.AsSpan().Clear();
        _physicalPresses.AsSpan().Clear();
        _returned.AsSpan().Clear();
    }

    private readonly record struct Slot(X11ImeKeyStamp Stamp, KeyInput Input, int Revision,
        X11KeyboardModifiers Modifiers, long Arrival, long Press, TextInputDeliverySequence? Delivery);

    private readonly record struct ReturnedKey(long Arrival, long Press);
}

internal readonly record struct X11ImeKeyStamp(ushort Sequence, byte Key, bool IsDown, uint Time, uint Window);
