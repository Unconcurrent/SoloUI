using SoloUI.Input;

namespace SoloUI.Platform.Windows;

// One identity per held button on this UI thread. Native release and replacement invalidate the same slot.
internal sealed class WindowsPresses
{
    private readonly Press[] _active = new Press[6];

    internal void Begin(nint window, PointerButton button, InputOrigin origin) =>
        _active[(int)button] = new Press(window, origin);

    internal void End(PointerButton button) => _active[(int)button] = default;

    internal void EndWindow(nint window)
    {
        for (var index = 1; index < _active.Length; index++)
        {
            if (_active[index].Window == window)
            {
                _active[index] = default;
            }
        }
    }

    internal void EndAll() => Array.Clear(_active);

    internal PointerButton Find(nint window, InputOrigin origin)
    {
        if (window != 0 && origin != InputOrigin.None)
        {
            var press = new Press(window, origin);
            for (var index = 1; index < _active.Length; index++)
            {
                if (_active[index] == press)
                {
                    return (PointerButton)index;
                }
            }
        }

        return PointerButton.None;
    }

    internal static PointerButton Button(uint message, uint extra) => message switch
    {
        >= 0x0201 and <= 0x0203 or >= 0x00a1 and <= 0x00a3 => PointerButton.Left,
        >= 0x0204 and <= 0x0206 or >= 0x00a4 and <= 0x00a6 => PointerButton.Right,
        >= 0x0207 and <= 0x0209 or >= 0x00a7 and <= 0x00a9 => PointerButton.Middle,
        >= 0x020b and <= 0x020d or >= 0x00ab and <= 0x00ad => (extra >> 16) switch
        {
            1 => PointerButton.Back,
            2 => PointerButton.Forward,
            _ => PointerButton.None,
        },
        _ => PointerButton.None,
    };

    internal static bool IsRelease(uint message) => message is 0x0202 or 0x0205 or 0x0208 or 0x020c;

    private readonly record struct Press(nint Window, InputOrigin Origin);
}
