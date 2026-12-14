using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.X11;

// The core tracker is the sole damage authority. SHM completion releases one
// slot; resize replaces storage only after that slot is no longer read.
[SupportedOSPlatform("linux")]
internal sealed unsafe class X11PixelBuffer(X11Connection connection) : IDisposable
{
    private LinuxSharedMemory? _memory;
    private byte[] _packed = [];
    private bool _disposed;

    internal uint Segment { get; private set; }

    internal bool Busy { get; private set; }

    internal Size Size { get; private set; }

    internal int Generation { get; private set; }

    internal Result<PlatformException> Ensure(Size size, int generation, bool shared)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Busy)
        {
            throw new InvalidOperationException("An X11 pixel buffer cannot change while the server reads it.");
        }

        if (_memory is not null && Size == size && Generation == generation)
        {
            return default;
        }

        Release();
        if (size.Width <= 0 || size.Height <= 0 || size.Width > short.MaxValue || size.Height > short.MaxValue)
        {
            return new(new PlatformException("The X11 image extent is outside native coordinate limits."));
        }

        var created = LinuxSharedMemory.Create(checked(size.Width * size.Height * 4));
        if (!created.IsSuccess)
        {
            return new(created.Error);
        }

        _memory = created.Value;
        Size = size;
        Generation = generation;
        if (shared)
        {
            int descriptor = LinuxPipeNative.Control(_memory.Descriptor, 1030, 0);
            if (descriptor < 0)
            {
                return default;
            }

            uint segment = connection.NewId();
            // libxcb takes ownership of the duplicate, even when its connection
            // fails. The mapping keeps its own descriptor for its full lifetime.
            var attached = connection.Check(XcbShmNative.Attach(connection.Handle, segment, descriptor, 1));
            if (attached.IsSuccess)
            {
                Segment = segment;
            }
            // A remote X server cannot receive local FDs. Keep the same pixel
            // storage and use ordinary PutImage rather than refusing the window.
        }

        return default;
    }

    internal void Copy(ReadOnlySpan<byte> pixels, ReadOnlySpan<Rectangle> damage)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_memory is null || Busy)
        {
            throw new InvalidOperationException("Copying requires an initialized free X11 pixel buffer.");
        }

        if (pixels.Length != _memory.Length)
        {
            throw new ArgumentException("The image must match the native buffer extent.", nameof(pixels));
        }

        var bounds = new Rectangle(Point.Empty, Size);
        foreach (var rectangle in damage)
        {
            if (rectangle.Width < 0 || rectangle.Height < 0 || !bounds.Contains(rectangle))
            {
                throw new ArgumentOutOfRangeException(nameof(damage));
            }

            for (int row = rectangle.Top; row < rectangle.Bottom; row++)
            {
                int offset = (row * Size.Width + rectangle.Left) * 4;
                pixels.Slice(offset, rectangle.Width * 4).CopyTo(_memory.Pixels.Slice(offset, rectangle.Width * 4));
            }
        }
    }

    internal Result<PlatformException> Present(uint window, uint graphics, byte depth, ReadOnlySpan<Rectangle> changed)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_memory is null || Busy)
        {
            throw new InvalidOperationException("Presenting requires an initialized free X11 pixel buffer.");
        }

        if (Segment != 0)
        {
            for (int index = 0; index < changed.Length; index++)
            {
                var rectangle = changed[index];
                _ = XcbShmNative.PutImage(connection.Handle, window, graphics,
                    (ushort)Size.Width, (ushort)Size.Height, (ushort)rectangle.X, (ushort)rectangle.Y,
                    (ushort)rectangle.Width, (ushort)rectangle.Height, (short)rectangle.X, (short)rectangle.Y,
                    depth, 2, (byte)(index == changed.Length - 1 ? 1 : 0), Segment, 0);
            }

            Busy = !changed.IsEmpty;
        }
        else if (!changed.IsEmpty)
        {
            var request = connection.ReadMaximumRequestLength();
            if (!request.IsSuccess) { return new(request.Error); }
            int limit = (int)Math.Min(int.MaxValue, request.Value * 4L - 64);
            foreach (var rectangle in changed)
            {
                var sent = SendCopied(window, graphics, depth, rectangle, limit);
                if (!sent.IsSuccess) { return sent; }
            }
        }

        return connection.Status();
    }

    internal void Completed() => Busy = false;

    private Result<PlatformException> SendCopied(uint window, uint graphics, byte depth, Rectangle rectangle, int limit)
    {
        var memory = _memory ?? throw new InvalidOperationException("The X11 pixel buffer has no storage.");
        int rowBytes = rectangle.Width * 4;
        int rowsPerRequest = Math.Min(rectangle.Height, limit / Math.Max(1, rowBytes));
        if (rowsPerRequest <= 0)
        {
            return new(new PlatformException("The X11 request limit cannot hold one image row."));
        }

        int capacity = rowBytes * rowsPerRequest;
        if (_packed.Length < capacity)
        {
            Array.Resize(ref _packed, capacity);
        }

        for (int row = rectangle.Top; row < rectangle.Bottom; row += rowsPerRequest)
        {
            int count = Math.Min(rowsPerRequest, rectangle.Bottom - row);
            for (int index = 0; index < count; index++)
            {
                memory.Pixels.Slice(((row + index) * Size.Width + rectangle.X) * 4, rowBytes)
                    .CopyTo(_packed.AsSpan(index * rowBytes, rowBytes));
            }

            fixed (byte* pointer = _packed)
            {
                _ = XcbWindowNative.PutImage(connection.Handle, 2, window, graphics, (ushort)rectangle.Width,
                    (ushort)count, (short)rectangle.X, (short)row, 0, depth, (uint)(rowBytes * count), pointer);
            }
        }

        return default;
    }

    private void Release()
    {
        if (Segment != 0)
        {
            _ = XcbShmNative.Detach(connection.Handle, Segment);
            Segment = 0;
        }

        _memory?.Dispose();
        _memory = null;
        Busy = false;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            Release();
        }
    }
}
