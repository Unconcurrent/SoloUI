using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace SoloUI.Platform.Wayland;

// The workspace lease gives each saved window its own compositor session, even across separate launches.
[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandWindowSession : IWaylandEvents, IDisposable
{
    private const uint _launch = 1;
    private const int _maxIdBytes = 4075; // 4096 bytes minus headers and the terminator, rounded to words.
    private readonly DesktopWindowSession _owner;
    private readonly string _desktop;
    private readonly WaylandProxy _session;
    private readonly WaylandProxy _toplevel;

    private WaylandWindowSession(WaylandConnection connection, DesktopWindowSession owner, string desktop)
    {
        _owner = owner;
        _desktop = desktop;
        _session = new(connection, this);
        _toplevel = new(connection, this);
    }

    internal bool RestoreRequested { get; private set; }
    internal bool ToplevelRestored { get; private set; }

    internal static WaylandWindowSession? Open(WaylandConnection connection, WaylandProxy manager, WaylandProxy toplevel,
        DesktopWindowSession owner, bool beforeFirstCommit)
    {
        // The desktop only scopes persisted tokens. Availability comes from the registry.
        string desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "";
        string? id = beforeFirstCommit && owner.Token is { } token && token.Desktop == desktop && ValidId(token.Id)
            ? token.Id : null;
        var opened = new WaylandWindowSession(connection, owner, desktop) { RestoreRequested = id is not null };
        if (opened.Bind(connection, manager, toplevel, id)) { return opened; }
        opened.Retire(remove: id is null);
        return null;
    }

    private bool Bind(WaylandConnection connection, WaylandProxy manager, WaylandProxy toplevel, string? id)
    {
        byte[]? encodedId = id is null ? null : Encoding.UTF8.GetBytes(id + '\0');
        Span<WaylandArgument> arguments = stackalloc WaylandArgument[3];
        arguments[0].Pointer = 0;
        arguments[1].Unsigned = _launch;
        fixed (byte* bytes = encodedId)
        {
            arguments[2].Pointer = (nint)bytes;
            nint session = manager.Create((uint)XdgSessionManagerV1Request.GetSession, connection.Protocols.XdgSessionV1,
                arguments, manager.Version);
            if (session == 0) { return false; }
            _session.Bind(session);
        }

        byte[] name = Encoding.UTF8.GetBytes(_owner.WindowId.ToString("N") + '\0');
        fixed (byte* bytes = name)
        {
            arguments[1].Pointer = toplevel.Handle;
            arguments[2].Pointer = (nint)bytes;
            var request = RestoreRequested ? XdgSessionV1Request.RestoreToplevel : XdgSessionV1Request.AddToplevel;
            nint binding = _session.Create((uint)request, connection.Protocols.XdgToplevelSessionV1, arguments, _session.Version);
            if (binding == 0) { return false; }
            _toplevel.Bind(binding);
        }
        return true;
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        if (ReferenceEquals(proxy, _toplevel))
        {
            ToplevelRestored = opcode == (uint)XdgToplevelSessionV1Event.Restored;
            return;
        }

        switch ((XdgSessionV1Event)opcode)
        {
            case XdgSessionV1Event.Created:
                string? id = Marshal.PtrToStringUTF8(arguments[0].Pointer);
                _owner.UpdateToken(ValidId(id) ? new(_desktop, id) : null);
                break;
            case XdgSessionV1Event.Replaced:
                ToplevelRestored = false;
                Dispose();
                _owner.UpdateToken(null);
                break;
        }
    }

    private static bool ValidId([NotNullWhen(true)] string? id) =>
        id is { Length: > 0 and <= _maxIdBytes } && !id.Contains('\0', StringComparison.Ordinal) &&
        Encoding.UTF8.GetByteCount(id) <= _maxIdBytes;

    public void Dispose() => Retire(remove: false);

    internal void Retire(bool remove)
    {
        _toplevel.Destroy((uint)XdgToplevelSessionV1Request.Destroy);
        _session.Destroy((uint)(remove ? XdgSessionV1Request.Remove : XdgSessionV1Request.Destroy));
        _toplevel.Dispose();
        _session.Dispose();
    }
}
