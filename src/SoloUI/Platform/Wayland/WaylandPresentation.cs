using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Wayland;

internal interface IWaylandPresentationHost
{
    WaylandConnection Connection { get; }

    WaylandProxy SharedMemory { get; }

    WaylandProxy Surface { get; }

    float Scale { get; }

    void PrepareCommit();

    void FrameReady();

    void PresentationAvailable();

    void PresentationFailed(PlatformException failure);

    void StorageReleased();
}

// The host grants frame readiness separately from native buffer availability.
// The only damage history is supplied by the shared PresentationTracker.
[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandPresentation : IWaylandEvents, IWaylandBufferEvents, IDisposable
{
    private readonly IWaylandPresentationHost _host;
    private readonly WaylandProxy _frame;
    private readonly WaylandShmBuffer[] _buffers;
    private bool _configured;
    private bool _ready = true;
    private bool _requested;
    private bool _waitingForBuffer;
    private bool _disposed;
    private Size _desiredSize;
    private int _desiredGeneration;

    internal WaylandPresentation(IWaylandPresentationHost host)
    {
        _host = host;
        _frame = new WaylandProxy(host.Connection, this);
        _buffers = [new(host.Connection, this), new(host.Connection, this), new(host.Connection, this)];
    }

    internal int BufferCount => _buffers.Length;

    internal bool IsMapped { get; private set; }

    internal bool HasLiveStorage => _buffers.Any(static buffer => !buffer.IsDisposed);

    internal void Configured() => _configured = true;

    internal void RequestFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _requested = true;
    }

    // Called only from the platform's Wait, never from the requesting turn.
    internal void EmitReady()
    {
        if (!_disposed && _configured && _ready && _requested)
        {
            _requested = false;
            _host.FrameReady();
        }
    }

    internal bool TryPresent(PresentationTracker tracker, ReadOnlySpan<byte> pixels)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_configured || !_ready)
        {
            throw new InvalidOperationException("Presentation requires a configured surface and display readiness.");
        }

        if (tracker.BufferCount != BufferCount)
        {
            throw new ArgumentException("The tracker must describe this surface's native buffer slots.", nameof(tracker));
        }

        if (tracker.PixelSize.Width == 0 || tracker.PixelSize.Height == 0)
        {
            // There is no native image to attach for an empty authoritative image.
            tracker.MarkPresented(0);
            return true;
        }

        _desiredSize = tracker.PixelSize;
        _desiredGeneration = tracker.Generation;
        // Prepare every free slot during generation preparation, including a
        // slot not yet needed by this compositor's current buffering pattern.
        foreach (WaylandShmBuffer candidate in _buffers)
        {
            if (!candidate.IsBusy && !PrepareStorage(candidate))
            {
                return false;
            }
        }

        for (int index = 0; index < _buffers.Length; index++)
        {
            WaylandShmBuffer buffer = _buffers[index];
            if (buffer.IsBusy)
            {
                continue;
            }

            buffer.CopyPixels(pixels, tracker.PendingDamage(index));
            if (!Commit(buffer, tracker.ChangedSinceLastPresent))
            {
                return false;
            }

            if (ScrollFrameTrace.Log.IsEnabled())
            {
                ScrollFrameTrace.Log.NativeHandoff(4 * ScrollFrameTrace.Area(tracker.PendingDamage(index)),
                    ScrollFrameTrace.Area(tracker.ChangedSinceLastPresent));
            }
            tracker.MarkPresented(index);
            _waitingForBuffer = false;
            return true;
        }

        _waitingForBuffer = true;
        return false;
    }

    internal void Unmapped()
    {
        IsMapped = false;
        _configured = false;
        _frame.Destroy();
        _ready = true;
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        if (ReferenceEquals(proxy, _frame) && opcode == (uint)WlCallbackEvent.Done)
        {
            _frame.Destroy();
            _ready = true;
            EmitReady();
        }
    }

    public void BufferReleased(WaylandShmBuffer buffer)
    {
        if (_disposed)
        {
            if (!HasLiveStorage)
            {
                _host.StorageReleased();
            }
        }
        else
        {
            // Retired generations catch up when released, without waiting for
            // a later frame to select the slot and allocate its replacement.
            if (_desiredSize.Width > 0 && !PrepareStorage(buffer))
            {
                return;
            }

            if (_waitingForBuffer)
            {
                _waitingForBuffer = false;
                _host.PresentationAvailable();
            }
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            IsMapped = false;
            _frame.Dispose();
            foreach (WaylandShmBuffer buffer in _buffers)
            {
                buffer.Dispose();
            }
        }
    }

    internal void ReleaseAfterDisconnect()
    {
        Dispose();
        foreach (WaylandShmBuffer buffer in _buffers)
        {
            buffer.ReleaseAfterDisconnect();
        }
    }

    private bool PrepareStorage(WaylandShmBuffer buffer)
    {
        var storage = buffer.EnsureStorage(_host.SharedMemory, _desiredSize, _desiredGeneration);
        if (!storage.IsSuccess)
        {
            _host.PresentationFailed(storage.Error);
            return false;
        }

        return true;
    }

    internal void PrepareGraphics(bool sync)
    {
        // EGL owns the buffer commit. Only synchronized windows wait for a compositor frame callback.
        if (sync)
        {
            if (!BeginCommit()) { throw new InvalidOperationException("Could not schedule GPU presentation."); }
        }
        else { _host.PrepareCommit(); }
        _ready = !sync;
        IsMapped = true;
    }

    private bool BeginCommit()
    {
        WaylandArgument callbackArgument = default;
        nint callback = _host.Surface.Create((uint)WlSurfaceRequest.Frame,
            _host.Connection.Protocols.WlCallback, new ReadOnlySpan<WaylandArgument>(&callbackArgument, 1), _host.Surface.Version);
        if (callback == 0)
        {
            _host.PresentationFailed(new PlatformException("Wayland could not allocate a frame callback."));
            return false;
        }

        _frame.Bind(callback);
        _host.PrepareCommit();
        return true;
    }

    private bool Commit(WaylandShmBuffer buffer, ReadOnlySpan<Rectangle> damage)
    {
        if (!BeginCommit()) { return false; }
        Span<WaylandArgument> attach = stackalloc WaylandArgument[3];
        attach[0].Pointer = buffer.Handle;
        attach[1].Signed = 0;
        attach[2].Signed = 0;
        _host.Surface.Send((uint)WlSurfaceRequest.Attach, attach);
        SendDamage(damage);
        buffer.MarkBusy();
        _ready = false;
        _host.Surface.Send((uint)WlSurfaceRequest.Commit, []);
        IsMapped = true;
        return true;
    }

    private void SendDamage(ReadOnlySpan<Rectangle> damage)
    {
        Span<WaylandArgument> arguments = stackalloc WaylandArgument[4];
        foreach (Rectangle rectangle in damage)
        {
            Rectangle area = rectangle;
            uint opcode = (uint)WlSurfaceRequest.DamageBuffer;
            if (_host.Surface.Version < 4)
            {
                float scale = _host.Scale;
                area = Rectangle.FromLTRB((int)MathF.Floor(rectangle.Left / scale), (int)MathF.Floor(rectangle.Top / scale),
                    (int)MathF.Ceiling(rectangle.Right / scale), (int)MathF.Ceiling(rectangle.Bottom / scale));
                opcode = (uint)WlSurfaceRequest.Damage;
            }

            arguments[0].Signed = area.X;
            arguments[1].Signed = area.Y;
            arguments[2].Signed = area.Width;
            arguments[3].Signed = area.Height;
            _host.Surface.Send(opcode, arguments);
        }
    }
}
