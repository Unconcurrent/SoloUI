using System.Drawing;
using System.Globalization;
using System.Runtime.Versioning;
using SoloUI.Drawing;
using SoloUI.Input;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class X11Cursors(X11Platform platform, uint format) : IDisposable
{
    private readonly X11CursorEntry?[] _entries = new X11CursorEntry[32];
    private long _use;
    private bool _disposed;
    private readonly string? _theme = Environment.GetEnvironmentVariable("XCURSOR_THEME");
    private readonly int _logicalSize = LogicalSize();

    internal void Set(X11Surface surface, Cursor cursor)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        surface.Cursor = cursor;
    }

    // Only native IDs are changed here; each prepared image is immutable.
    // This runs in Wait after native destruction and input have been collected.
    internal void Apply()
    {
        foreach (var surface in platform.Surfaces)
        {
            float scale = surface.Configuration.Scale;
            if (surface.IsDisposed || !surface.Mapped || scale <= 0
                || (ReferenceEquals(surface.PresentedCursor, surface.Cursor) && surface.CursorScale == scale))
            {
                continue;
            }

            var selected = Find(surface.Cursor, scale);
            if (!selected.IsSuccess)
            {
                platform.ReportFailure(selected.Error);
                return;
            }

            uint cursor = selected.Value;
            _ = XcbWindowNative.Attributes(platform.Desktop.Connection.Handle, surface.Window, 1 << 14, &cursor);
            surface.PresentedCursor = surface.Cursor;
            surface.CursorScale = scale;
        }
    }

    private Result<uint, PlatformException> Find(Cursor cursor, float scale)
    {
        int available = 0;
        for (int index = 0; index < _entries.Length; index++)
        {
            var entry = _entries[index];
            if (entry is not null && ReferenceEquals(entry.Cursor, cursor) && entry.Scale == scale)
            {
                entry.Use = ++_use;
                return new(entry.Native);
            }

            if (entry is null || (_entries[available] is { } oldest && entry.Use < oldest.Use))
            {
                available = index;
            }
        }

        var prepared = cursor.Kind == SystemCursor.Custom ? CreateBitmap(cursor, scale) : CreateNamed(cursor.Kind, scale);
        if (!prepared.IsSuccess)
        {
            return prepared;
        }

        if (_entries[available] is { } replaced)
        {
            _ = XcbCursorNative.FreeCursor(platform.Desktop.Connection.Handle, replaced.Native);
        }

        _entries[available] = new(cursor, scale, prepared.Value, ++_use);
        return prepared;
    }

    private Result<uint, PlatformException> CreateBitmap(Cursor cursor, float scale) =>
        X11CursorImage.Create(platform.Desktop.Connection, format, cursor.Pixels,
            new Size(cursor.PixelWidth, cursor.PixelHeight), cursor.Size, cursor.HotSpot, scale);

    internal Result<uint, PlatformException> CreateDragImage(Bitmap image, Point hotSpot) =>
        X11CursorImage.Create(platform.Desktop.Connection, format, image.Pixels,
            new Size(image.Width, image.Height), new SizeF(image.Width, image.Height), hotSpot, 1);

    private Result<uint, PlatformException> CreateNamed(SystemCursor kind, float scale)
    {
        var created = LinuxCursorTheme.Create(_theme, checked(_logicalSize * Math.Max(1, (int)MathF.Ceiling(scale))));
        if (!created.IsSuccess)
        {
            return CreateBitmap(CursorArtwork.Get(kind), scale);
        }

        using var theme = created.Value;
        var cursor = theme.GetCursor(kind);
        if (!cursor.IsSuccess)
        {
            return CreateBitmap(CursorArtwork.Get(kind), scale);
        }

        int count = theme.FrameCount(cursor.Value);
        if (count <= 0)
        {
            return new(new PlatformException("The X11 cursor theme supplied no image frames."));
        }

        var frames = new X11AnimatedFrame[count];
        uint result = 0;
        try
        {
            for (int index = 0; index < frames.Length; index++)
            {
                var frame = theme.FrameAt(cursor.Value, index);
                if (!frame.IsSuccess)
                {
                    return new(frame.Error);
                }

                var image = frame.Value;
                var pixels = new ReadOnlySpan<byte>((void*)image.Pixels, checked(image.PixelSize.Width * image.PixelSize.Height * 4));
                var size = new SizeF((float)image.PixelSize.Width * _logicalSize / image.NominalSize,
                    (float)image.PixelSize.Height * _logicalSize / image.NominalSize);
                var hotSpot = new PointF((float)image.HotSpot.X * _logicalSize / image.NominalSize,
                    (float)image.HotSpot.Y * _logicalSize / image.NominalSize);
                var native = X11CursorImage.Create(platform.Desktop.Connection, format, pixels, image.PixelSize, size, hotSpot, scale);
                if (!native.IsSuccess)
                {
                    return native;
                }

                frames[index] = new(native.Value, Math.Max(1, image.Duration));
            }

            result = frames[0].Cursor;
            if (frames.Length > 1)
            {
                uint animated = platform.Desktop.Connection.NewId();
                fixed (X11AnimatedFrame* pointer = frames)
                {
                    var composed = platform.Desktop.Connection.Check(XcbCursorNative.AnimatedCursor(
                        platform.Desktop.Connection.Handle, animated, (uint)frames.Length, pointer));
                    if (composed.IsSuccess)
                    {
                        result = animated;
                    }
                }
            }

            return new(result);
        }
        finally
        {
            foreach (var frame in frames)
            {
                if (frame.Cursor != 0 && frame.Cursor != result)
                {
                    _ = XcbCursorNative.FreeCursor(platform.Desktop.Connection.Handle, frame.Cursor);
                }
            }
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            foreach (var entry in _entries)
            {
                if (entry is not null)
                {
                    _ = XcbCursorNative.FreeCursor(platform.Desktop.Connection.Handle, entry.Native);
                }
            }

            Array.Clear(_entries);
        }
    }

    private static int LogicalSize() => int.TryParse(Environment.GetEnvironmentVariable("XCURSOR_SIZE"),
        NumberStyles.None, CultureInfo.InvariantCulture, out int size) && size > 0 ? size : 24;
}

internal sealed class X11CursorEntry(Cursor cursor, float scale, uint native, long use)
{
    internal Cursor Cursor { get; } = cursor;

    internal float Scale { get; } = scale;

    internal uint Native { get; } = native;

    internal long Use { get; set; } = use;
}
