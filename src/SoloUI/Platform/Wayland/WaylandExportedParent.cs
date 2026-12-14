using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.Wayland;

// Keeps the foreign handle alive for exactly the owning portal interaction.
// Absence uses the portal's empty-parent form; it never invents screen positions.
[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandExportedParent : IWaylandEvents, ILinuxPortalParent
{
    private readonly WaylandProxy _exported;
    private readonly TimeProvider _time;
    private readonly long _deadline;
    private bool _disposed;

    private WaylandExportedParent(WaylandDesktop desktop)
    {
        _exported = new(desktop.Connection, this);
        _time = desktop.Time;
        _deadline = (long)Int128.Min(long.MaxValue, (Int128)_time.GetTimestamp() + (Int128)_time.TimestampFrequency * 5);
    }

    public bool Ready { get; private set; }

    public long Deadline => Ready ? long.MaxValue : _deadline;

    public string Identifier { get; private set; } = string.Empty;

    public PlatformException? Failure { get; private set; }

    internal static Result<WaylandExportedParent, PlatformException> Create(WaylandWindowAdapter owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ObjectDisposedException.ThrowIf(owner.IsDisposed, owner);
        var desktop = owner.Platform.Desktop;
        var parent = new WaylandExportedParent(desktop);
        bool transferred = false;
        try
        {
            if (!desktop.Exporter.IsBound)
            {
                parent.Ready = true;
                transferred = true;
                return new(parent);
            }

            Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
            arguments[0].Pointer = 0;
            arguments[1].Pointer = owner.Surface.Handle;
            nint exported = desktop.Exporter.Create((uint)ZxdgExporterV2Request.ExportToplevel,
                desktop.Connection.Protocols.ZxdgExportedV2, arguments, 1);
            if (exported == 0)
            {
                return new(new PlatformException("The compositor could not export the portal parent window."));
            }

            parent._exported.Bind(exported);
            transferred = true;
            return new(parent);
        }
        finally
        {
            if (!transferred)
            {
                parent.Dispose();
            }
        }
    }

    public void CheckDeadline()
    {
        if (!Ready && _time.GetTimestamp() >= _deadline)
        {
            Ready = true;
            Failure = new PlatformException("The compositor did not return the exported dialog parent.");
        }
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        if (Ready || opcode != (uint)ZxdgExportedV2Event.Handle)
        {
            return;
        }

        string? handle = Marshal.PtrToStringUTF8(arguments[0].Pointer);
        Ready = true;
        if (string.IsNullOrEmpty(handle))
        {
            Failure = new PlatformException("The compositor returned an empty exported window handle.");
            return;
        }

        Identifier = "wayland:" + handle;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _exported.Destroy((uint)ZxdgExportedV2Request.Destroy);
            _exported.Dispose();
        }
    }
}
