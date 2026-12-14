using SoloUI.Platform.Linux;
using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Input;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandCursorPresenter : IWaylandEvents, IDisposable
{
    private readonly WaylandWindowGlobals _globals;
    private readonly WaylandProxy? _manager;
    private readonly WaylandProxy _shape;
    private readonly WaylandCursorImages _images;
    private readonly TimeProvider _time;
    private readonly string? _themeName;
    private readonly int _logicalSize;
    private WaylandPointer? _pointer;
    private WaylandProxy? _shapePointer;
    private LinuxCursorTheme? _theme;
    private Cursor? _bitmap;
    private nint _themeCursor;
    private nint _focus;
    private uint _enterSerial;
    private SystemCursor _kind;
    private int _themeScale;
    private float _imageScale;
    private long _animationStart;
    private bool _disposed;
    private bool _usingShape;

    internal WaylandCursorPresenter(in WaylandWindowGlobals globals, WaylandProxy? manager,
        TimeProvider time, string? themeName, int logicalSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(logicalSize);
        _globals = globals;
        _manager = manager;
        _time = time;
        _themeName = themeName;
        _logicalSize = logicalSize;
        _shape = new(globals.Connection, this);
        _images = new(globals);
    }

    internal long Deadline { get; private set; } = long.MaxValue;

    internal bool Pending => _images.WaitingForBuffer;

    internal bool HasLiveStorage => _images.HasLiveStorage;

    internal WaylandCursorGeometry? CurrentGeometry => _images.CurrentGeometry;

    // Called only during Wait, after the framework resolves cursor priority.
    internal Result<PlatformException> Set(WaylandPointer? pointer, Cursor cursor, float scale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(cursor);
        return cursor.Kind == SystemCursor.Custom ? SetBitmap(pointer, cursor, scale) : SetNamed(pointer, cursor.Kind, scale);
    }

    internal Result<PlatformException> SetNamed(WaylandPointer? pointer, SystemCursor kind, float scale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        uint shape = WaylandCursorNames.Shape(kind);
        ValidateScale(scale);
        if (pointer is null || pointer.Focus == 0)
        {
            Suspend();
            if (pointer is null)
            {
                _shape.Destroy((uint)WpCursorShapeDeviceV1Request.Destroy);
                _shapePointer = null;
            }

            return default;
        }

        bool systemShape = _manager is { IsBound: true };
        int themeScale = Math.Max(1, checked((int)MathF.Ceiling(scale)));
        if (ReferenceEquals(_pointer, pointer) && _focus == pointer.Focus && _enterSerial == pointer.EnterSerial
            && _kind == kind && systemShape == _usingShape
            && (systemShape || ((_bitmap is not null || _themeScale == themeScale) && _imageScale == scale)))
        {
            return Refresh();
        }

        _bitmap = null;
        var result = systemShape ? SetShape(pointer, shape) : SetTheme(pointer, kind, themeScale, scale);
        if (result.IsSuccess)
        {
            RememberPointer(pointer, kind, scale);
            _usingShape = systemShape;
        }

        return result;
    }

    internal Result<PlatformException> Refresh()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_pointer is null || !_pointer.Proxy.IsBound || _pointer.Focus != _focus || _pointer.EnterSerial != _enterSerial)
        {
            Deadline = long.MaxValue;
            return default;
        }

        if (_bitmap is { } bitmap)
        {
            return Pending ? SetBitmap(_pointer, bitmap, _imageScale, _kind) : default;
        }

        if (_theme is null || (!Pending && (Deadline == long.MaxValue || _time.GetTimestamp() < Deadline)))
        {
            return default;
        }

        Int128 elapsed = ((Int128)_time.GetTimestamp() - _animationStart) * 1000 / _time.TimestampFrequency;
        var frame = _theme.GetFrame(_themeCursor, (uint)(elapsed % (1L << 32)));
        if (!frame.IsSuccess)
        {
            return new(frame.Error);
        }

        var presented = PresentTheme(_pointer, _theme, frame.Value, _imageScale);
        if (!presented.IsSuccess)
        {
            return new(presented.Error);
        }

        Schedule(presented.Value ? frame.Value.Duration : 0);
        return default;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            Deadline = long.MaxValue;
            _shape.Destroy((uint)WpCursorShapeDeviceV1Request.Destroy);
            _shape.Dispose();
            _images.Dispose();
            _theme?.Dispose();
            _theme = null;
            _bitmap = null;
        }
    }

    internal void ReleaseAfterDisconnect()
    {
        Dispose();
        _images.ReleaseAfterDisconnect();
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        // Cursor-shape devices have no events.
    }

    private Result<PlatformException> SetBitmap(WaylandPointer? pointer, Cursor cursor, float scale,
        SystemCursor kind = SystemCursor.Custom)
    {
        ValidateScale(scale);
        if (pointer is null || pointer.Focus == 0)
        {
            Suspend();
            return default;
        }

        if (ReferenceEquals(_bitmap, cursor) && ReferenceEquals(_pointer, pointer) && _focus == pointer.Focus
            && _enterSerial == pointer.EnterSerial && _imageScale == scale && !Pending)
        {
            return default;
        }

        var source = new WaylandCursorSource(cursor, 0, cursor.Pixels, new Size(cursor.PixelWidth, cursor.PixelHeight),
            cursor.Size, cursor.HotSpot);
        var presented = _images.Present(pointer, source, scale);
        if (!presented.IsSuccess)
        {
            return new(presented.Error);
        }

        _bitmap = cursor;
        _usingShape = false;
        RememberPointer(pointer, kind, scale);
        Deadline = long.MaxValue;
        return default;
    }

    private Result<PlatformException> SetShape(WaylandPointer pointer, uint shape)
    {
        WaylandProxy manager = _manager ?? throw new InvalidOperationException("No cursor-shape manager is bound.");
        if (!_shape.IsBound || !ReferenceEquals(_shapePointer, pointer.Proxy))
        {
            _shape.Destroy((uint)WpCursorShapeDeviceV1Request.Destroy);
            Span<WaylandArgument> create = stackalloc WaylandArgument[2];
            create[0].Pointer = 0;
            create[1].Pointer = pointer.Proxy.Handle;
            nint handle = manager.Create((uint)WpCursorShapeManagerV1Request.GetPointer,
                _globals.Connection.Protocols.WpCursorShapeDeviceV1, create, manager.Version);
            if (handle == 0)
            {
                return new(new PlatformException("Wayland could not allocate the cursor-shape device."));
            }

            _shape.Bind(handle);
            _shapePointer = pointer.Proxy;
        }

        Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
        arguments[0].Unsigned = pointer.EnterSerial;
        arguments[1].Unsigned = shape;
        _shape.Send((uint)WpCursorShapeDeviceV1Request.SetShape, arguments);
        _images.CancelPending();
        Deadline = long.MaxValue;
        return default;
    }

    private Result<PlatformException> SetTheme(WaylandPointer pointer, SystemCursor kind, int themeScale, float scale)
    {
        LinuxCursorTheme? theme = _theme;
        bool replace = theme is null || _themeScale != themeScale;
        if (replace)
        {
            var created = LinuxCursorTheme.Create(_themeName, checked(_logicalSize * themeScale));
            if (!created.IsSuccess)
            {
                return SetBitmap(pointer, CursorArtwork.Get(kind), scale, kind);
            }

            theme = created.Value;
        }

        if (theme is null)
        {
            throw new InvalidOperationException("A cursor theme must be prepared before selecting an image.");
        }

        bool transferred = !replace;
        try
        {
            var cursor = theme.GetCursor(kind);
            if (!cursor.IsSuccess)
            {
                return SetBitmap(pointer, CursorArtwork.Get(kind), scale, kind);
            }

            var frame = theme.GetFrame(cursor.Value, 0);
            if (!frame.IsSuccess)
            {
                return new(frame.Error);
            }

            var presented = PresentTheme(pointer, theme, frame.Value, scale);
            if (!presented.IsSuccess)
            {
                return new(presented.Error);
            }

            LinuxCursorTheme? previous = _theme;
            _theme = theme;
            _themeCursor = cursor.Value;
            _themeScale = themeScale;
            _animationStart = _time.GetTimestamp();
            transferred = true;
            if (replace)
            {
                previous?.Dispose();
            }

            Schedule(presented.Value ? frame.Value.Duration : 0);
            return default;
        }
        finally
        {
            if (!transferred)
            {
                theme.Dispose();
            }
        }
    }

    private Result<bool, PlatformException> PresentTheme(WaylandPointer pointer, LinuxCursorTheme theme,
        in LinuxCursorFrame frame, float scale)
    {
        var pixels = new ReadOnlySpan<byte>((void*)frame.Pixels, checked(frame.PixelSize.Width * frame.PixelSize.Height * 4));
        var size = new SizeF((float)frame.PixelSize.Width * _logicalSize / frame.NominalSize,
            (float)frame.PixelSize.Height * _logicalSize / frame.NominalSize);
        var hotSpot = new PointF((float)frame.HotSpot.X * _logicalSize / frame.NominalSize,
            (float)frame.HotSpot.Y * _logicalSize / frame.NominalSize);
        var source = new WaylandCursorSource(theme, frame.Pixels, pixels, frame.PixelSize, size, hotSpot);
        return _images.Present(pointer, source, scale);
    }

    private void RememberPointer(WaylandPointer pointer, SystemCursor kind, float scale)
    {
        _pointer = pointer;
        _focus = pointer.Focus;
        _enterSerial = pointer.EnterSerial;
        _kind = kind;
        _imageScale = scale;
    }

    private void Suspend()
    {
        _pointer = null;
        _bitmap = null;
        _focus = 0;
        _images.CancelPending();
        Deadline = long.MaxValue;
    }

    private void Schedule(uint milliseconds)
    {
        Int128 duration = ((Int128)milliseconds * _time.TimestampFrequency + 999) / 1000;
        Deadline = milliseconds == 0 ? long.MaxValue : (long)Int128.Min(long.MaxValue, _time.GetTimestamp() + duration);
    }

    private static void ValidateScale(float scale)
    {
        if (!(scale > 0 && float.IsFinite(scale)))
        {
            throw new ArgumentOutOfRangeException(nameof(scale));
        }
    }
}
