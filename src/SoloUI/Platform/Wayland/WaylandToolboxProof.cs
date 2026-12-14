using System.Runtime.Versioning;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandToolboxProof(WaylandConnection connection) : IWaylandEvents, IDisposable
{
    private const int _closeOnExec = 0x80000;
    private WaylandProxy? _barrier;
    private int _reader = -1;
    private LinuxPipeIdentity _identity;

    internal bool Request(WaylandDataOffer offer)
    {
        int* descriptors = stackalloc int[2];
        if (LinuxPipeNative.Create(descriptors, _closeOnExec) != 0) { return false; }
        _reader = descriptors[0];
        try
        {
            if (!LinuxPipeIdentity.TryRead(_reader, out _identity)) { return false; }
            offer.RequestReceive(WaylandToolboxSource.EncodedMime, descriptors[1]);
            _barrier = new(connection, this);
            return connection.TryBindSync(_barrier);
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        finally { _ = LinuxPollNative.Close(descriptors[1]); }
    }

    internal bool Matches(int descriptor) => _reader >= 0 &&
        LinuxPipeIdentity.TryRead(descriptor, out var identity) && identity == _identity;

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments) => Dispose();

    public void Dispose()
    {
        _barrier?.Dispose();
        _barrier = null;
        if (_reader >= 0)
        {
            _ = LinuxPollNative.Close(_reader);
            _reader = -1;
        }
    }
}
