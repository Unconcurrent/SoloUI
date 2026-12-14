using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed unsafe class X11WindowManager(X11Connection connection, X11Atoms atoms)
{
    private readonly HashSet<uint> _supported = [];

    internal bool HasSystemChrome { get; private set; }

    internal float? FontScale { get; private set; }
    internal bool CanChangeDesktop => HasSystemChrome && Supports("_NET_WM_DESKTOP") &&
        Supports("_NET_CURRENT_DESKTOP") && DesktopCount > 1;
    internal uint DesktopCount { get; private set; }

    internal Rectangle? WorkArea { get; private set; }

    internal bool Supports(string operation) => _supported.Contains(atoms[operation]);

    internal void Refresh()
    {
        _supported.Clear();
        var supported = X11PropertyReply.Read(connection, connection.Screen.Root, atoms["_NET_SUPPORTED"], 4);
        if (supported.IsSuccess)
        {
            using var value = supported.Value;
            if (value.Type == 4 && value.Format == 32)
            {
                foreach (uint atom in MemoryMarshal.Cast<byte, uint>(value.Bytes))
                {
                    _supported.Add(atom);
                }
            }
        }

        var manager = X11PropertyReply.Read(connection, connection.Screen.Root, atoms["_NET_SUPPORTING_WM_CHECK"], 33);
        HasSystemChrome = false;
        if (manager.IsSuccess)
        {
            using var value = manager.Value;
            if (value.Type == 33 && value.Format == 32 && value.Bytes.Length == 4)
            {
                uint window = MemoryMarshal.Read<uint>(value.Bytes);
                // EWMH requires the manager's child window to point to itself;
                // a stale root property must not promise server decorations.
                var confirmation = X11PropertyReply.Read(connection, window, atoms["_NET_SUPPORTING_WM_CHECK"], 33);
                if (confirmation.IsSuccess)
                {
                    using var child = confirmation.Value;
                    HasSystemChrome = child.Type == 33 && child.Format == 32 && child.Bytes.Length == 4
                        && MemoryMarshal.Read<uint>(child.Bytes) == window;
                }
            }
        }

        var resources = X11PropertyReply.Read(connection, connection.Screen.Root, atoms["RESOURCE_MANAGER"], 31, 1048576);
        FontScale = null;
        if (resources.IsSuccess)
        {
            using var value = resources.Value;
            if (value.Type == 31 && value.Format == 8)
            {
                FontScale = ReadFontScale(Encoding.Latin1.GetString(value.Bytes));
            }
        }
        DesktopCount = ReadCardinal(connection.Screen.Root, "_NET_NUMBER_OF_DESKTOPS") ?? 0;
        WorkArea = ReadWorkArea();
    }

    internal void Send(uint window, string message, uint first, uint second = 0, uint third = 0, uint fourth = 0, uint fifth = 0) =>
        _ = SendRequest(window, message, first, second, third, fourth, fifth);

    internal Result<PlatformException> SendRequest(uint window, string message, uint first, uint second = 0,
        uint third = 0, uint fourth = 0, uint fifth = 0)
    {
        Span<byte> bytes = stackalloc byte[32];
        bytes.Clear();
        bytes[0] = 33;
        bytes[1] = 32;
        fixed (byte* pointer = bytes)
        {
            *(uint*)(pointer + 4) = window;
            *(uint*)(pointer + 8) = atoms[message];
            *(uint*)(pointer + 12) = first;
            *(uint*)(pointer + 16) = second;
            *(uint*)(pointer + 20) = third;
            *(uint*)(pointer + 24) = fourth;
            *(uint*)(pointer + 28) = fifth;
            return connection.Check(XcbWindowNative.SendEventChecked(connection.Handle, 0, connection.Screen.Root,
                (1 << 19) | (1 << 20), pointer));
        }
    }

    internal uint? ReadCardinal(uint window, string name)
    {
        const uint cardinal = 6;
        var read = X11PropertyReply.Read(connection, window, atoms[name], cardinal, sizeof(uint));
        if (!read.IsSuccess) { return null; }
        using var value = read.Value;
        return value.Type == cardinal && value.Format == 32 && value.Bytes.Length == sizeof(uint)
            ? MemoryMarshal.Read<uint>(value.Bytes) : null;
    }

    internal uint? ReadCurrentDesktop() => ReadCardinal(connection.Screen.Root, "_NET_CURRENT_DESKTOP");

    private Rectangle? ReadWorkArea()
    {
        uint desktop = ReadCurrentDesktop() ?? 0;
        var read = X11PropertyReply.Read(connection, connection.Screen.Root, atoms["_NET_WORKAREA"], 6);
        if (!read.IsSuccess) { return null; }
        using var areas = read.Value;
        if (areas.Type != 6 || areas.Format != 32 || desktop >= (uint)(areas.Bytes.Length / 16)) { return null; }
        var rect = MemoryMarshal.Cast<byte, int>(areas.Bytes.Slice(checked((int)desktop * 16), 16));
        return rect[2] > 0 && rect[3] > 0 &&
            (long)rect[0] + rect[2] <= int.MaxValue && (long)rect[1] + rect[3] <= int.MaxValue
            ? new Rectangle(rect[0], rect[1], rect[2], rect[3]) : null;
    }

    private static float? ReadFontScale(string resources)
    {
        float? scale = null;
        foreach (var line in resources.AsSpan().EnumerateLines())
        {
            int separator = line.IndexOf(':');
            if (separator < 0 || !line[..separator].Trim().Equals("Xft.dpi", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (float.TryParse(line[(separator + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float dpi)
                && float.IsFinite(dpi) && dpi / 96 > 0)
            {
                scale = dpi / 96;
            }
        }

        return scale;
    }
}
