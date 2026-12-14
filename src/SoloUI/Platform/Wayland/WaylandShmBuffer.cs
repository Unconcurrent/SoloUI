using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.Wayland;

internal interface IWaylandBufferEvents
{
    void BufferReleased(WaylandShmBuffer buffer);
}

// One fixed presentation slot. It holds no damage history: the shared core
// PresentationTracker supplies every rectangle copied into this slot.
[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandShmBuffer : IWaylandEvents, IDisposable
{
    private readonly WaylandConnection _connection;
    private readonly IWaylandBufferEvents? _events;
    private readonly WaylandProxy _buffer;
    private readonly WaylandProxy _pool;
    private LinuxSharedMemory? _memory;
    private bool _disposeRequested;

    internal WaylandShmBuffer(WaylandConnection connection, IWaylandBufferEvents? events)
    {
        _connection = connection;
        _events = events;
        _buffer = new WaylandProxy(connection, this);
        _pool = new WaylandProxy(connection, this);
    }

    internal bool IsBusy { get; private set; }

    internal bool IsDisposed { get; private set; }

    internal Size PixelSize { get; private set; }

    internal int Generation { get; private set; }

    internal nint Handle => _buffer.Handle;

    internal Result<PlatformException> EnsureStorage(WaylandProxy sharedMemory, Size pixelSize, int generation)
    {
        ObjectDisposedException.ThrowIf(_disposeRequested, this);
        if (IsBusy)
        {
            throw new InvalidOperationException("A shared buffer still read by the compositor cannot be resized.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelSize.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelSize.Height);
        if (_memory is not null && PixelSize == pixelSize && Generation == generation)
        {
            return default;
        }

        ReleaseStorage();
        int stride = checked(pixelSize.Width * 4);
        int length = checked(stride * pixelSize.Height);
        var created = LinuxSharedMemory.Create(length);
        if (!created.IsSuccess)
        {
            return new(created.Error);
        }

        LinuxSharedMemory memory = created.Value;
        bool transferred = false;
        try
        {
            Span<WaylandArgument> poolArguments = stackalloc WaylandArgument[3];
            poolArguments[0].Pointer = 0;
            poolArguments[1].Signed = memory.Descriptor;
            poolArguments[2].Signed = length;
            nint pool = sharedMemory.Create((uint)WlShmRequest.CreatePool, _connection.Protocols.WlShmPool,
                poolArguments, sharedMemory.Version);
            if (pool == 0)
            {
                return new(new PlatformException("Wayland could not allocate a shared pixel pool."));
            }

            _pool.Bind(pool);
            Span<WaylandArgument> arguments = stackalloc WaylandArgument[6];
            arguments[0].Pointer = 0;
            arguments[1].Signed = 0;
            arguments[2].Signed = pixelSize.Width;
            arguments[3].Signed = pixelSize.Height;
            arguments[4].Signed = stride;
            // WL_SHM_FORMAT_ARGB8888 is premultiplied BGRA8 on Linux x64/Arm64.
            arguments[5].Unsigned = 0;
            nint buffer = _pool.Create((uint)WlShmPoolRequest.CreateBuffer, _connection.Protocols.WlBuffer,
                arguments, _pool.Version);
            if (buffer == 0)
            {
                return new(new PlatformException("Wayland could not allocate a shared pixel buffer."));
            }

            _buffer.Bind(buffer);
            _memory = memory;
            PixelSize = pixelSize;
            Generation = generation;
            transferred = true;
            return default;
        }
        finally
        {
            // The server keeps the pool's storage while its buffers need it.
            _pool.Destroy((uint)WlShmPoolRequest.Destroy);
            if (!transferred)
            {
                _buffer.Destroy((uint)WlBufferRequest.Destroy);
                memory.Dispose();
            }
        }
    }

    internal void CopyPixels(ReadOnlySpan<byte> pixels, ReadOnlySpan<Rectangle> damage)
    {
        ObjectDisposedException.ThrowIf(_disposeRequested, this);
        if (IsBusy || _memory is null)
        {
            throw new InvalidOperationException("Copying pixels requires a free initialized native buffer.");
        }

        if (pixels.Length != _memory.Length)
        {
            throw new ArgumentException("The window image must match the native buffer extent.", nameof(pixels));
        }

        Span<byte> destination = _memory.Pixels;
        int stride = PixelSize.Width * 4;
        var bounds = new Rectangle(Point.Empty, PixelSize);
        foreach (Rectangle rectangle in damage)
        {
            if (rectangle.Width < 0 || rectangle.Height < 0 || !bounds.Contains(rectangle))
            {
                throw new ArgumentOutOfRangeException(nameof(damage), "Buffer damage must stay inside the window image.");
            }

            int bytes = rectangle.Width * 4;
            for (int row = rectangle.Top; row < rectangle.Bottom; row++)
            {
                int offset = row * stride + rectangle.Left * 4;
                pixels.Slice(offset, bytes).CopyTo(destination.Slice(offset, bytes));
            }
        }
    }

    internal void MarkBusy()
    {
        ObjectDisposedException.ThrowIf(_disposeRequested, this);
        if (IsBusy || !_buffer.IsBound)
        {
            throw new InvalidOperationException("Presenting requires a free initialized native buffer.");
        }

        IsBusy = true;
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        if (ReferenceEquals(proxy, _buffer) && opcode == (uint)WlBufferEvent.Release)
        {
            IsBusy = false;
            if (_disposeRequested)
            {
                ReleaseStorage();
                IsDisposed = true;
            }

            _events?.BufferReleased(this);
        }
    }

    public void Dispose()
    {
        _disposeRequested = true;
        if (!IsBusy && !IsDisposed)
        {
            ReleaseStorage();
            IsDisposed = true;
        }
    }

    // After disconnect, no callback can arrive. The compositor retains its own
    // mapping until it finishes; releasing this client's mapping cannot overwrite it.
    internal void ReleaseAfterDisconnect()
    {
        if (!_connection.IsDisposed)
        {
            throw new InvalidOperationException("Busy storage can be abandoned only after its connection closed.");
        }

        IsBusy = false;
        Dispose();
    }

    private void ReleaseStorage()
    {
        _buffer.Destroy((uint)WlBufferRequest.Destroy);
        _memory?.Dispose();
        _memory = null;
        PixelSize = Size.Empty;
        Generation = 0;
    }
}
