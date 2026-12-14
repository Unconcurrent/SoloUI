using SoloUI.Platform;

namespace SoloUI.Input;

/// <summary>Describes a key press, repeat or release. Typed text arrives separately as text input.</summary>
/// <remarks>
/// <see cref="RoutedInputEventArgs.Modifiers"/> are the modifiers held before this key, on every platform: pressing Shift
/// reports no Shift, releasing it still reports Shift, and the next event sees the change.
/// </remarks>
public sealed class KeyEventArgs : RoutedInputEventArgs
{
    internal KeyEventArgs()
    {
    }

    /// <summary>Gets the logical key after the layout, lock state and remapping, for every key (see <see cref="Input.Key"/>).</summary>
    public Key Key { get; private set; }

    /// <summary>Gets the key's position, the key at that place on a US keyboard, independent of layout and remapping.</summary>
    public Key PhysicalKey { get; private set; }

    /// <summary>Gets whether this press repeats a held key.</summary>
    public bool IsRepeat { get; private set; }

    /// <summary>Gets the window's focus epoch when the event was routed, so a suspended delivery can tell focus moved since.</summary>
    internal int FocusEpoch { get; private set; }

    internal bool IsDown { get; private set; }
    internal KeyTextStroke TextKey { get; private set; }

    internal TextInputDeliverySequence? TextDelivery { get; private set; }
    internal NativeClipboardKey? NativeClipboard { get; private set; }

    internal void Reset(Key key, Key physicalKey, bool isRepeat, KeyModifiers modifiers, long timestamp, int focusEpoch,
        TextInputDeliverySequence? textDelivery = null, bool isDown = true, KeyTextStroke textKey = default,
        NativeClipboardKey? nativeClipboard = null)
    {
        Handled = false;
        Invocation = default;
        FocusEpoch = focusEpoch;
        TextDelivery = textDelivery;
        TextKey = textKey;
        NativeClipboard = nativeClipboard;
        Key = key;
        PhysicalKey = physicalKey;
        IsDown = isDown;
        IsRepeat = isRepeat;
        Modifiers = modifiers;
        Timestamp = timestamp;
    }

    internal void ClearTextDelivery() => TextDelivery = null;
}
