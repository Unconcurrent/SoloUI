using System.Drawing;
using System.Runtime.Versioning;
using System.Text;
using SoloUI.Input;

namespace SoloUI.Platform.Linux;

internal readonly record struct LinuxCursorFrame(nint Pixels, Size PixelSize, uint NominalSize, Point HotSpot, uint Duration);

// Cold system-theme file decoding only. Nominal size and immutable ARGB pixels
// stay available to the common managed resampler; native buffer geometry is ours.
[SupportedOSPlatform("linux")]
internal sealed unsafe class LinuxCursorTheme : IDisposable
{
    private readonly byte[]? _name;
    private readonly int _pixelSize;
    private static readonly int _kindCount = Enum.GetValues<SystemCursor>().Length;
    private readonly nint[] _cursors = new nint[_kindCount];
    private bool _disposed;

    private LinuxCursorTheme(string? name, int pixelSize)
    {
        _name = name is null ? null : Encoding.UTF8.GetBytes(name + '\0');
        _pixelSize = pixelSize;
    }

    internal static Result<LinuxCursorTheme, PlatformException> Create(string? name, int pixelSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelSize);
        if (name?.Contains('\0', StringComparison.Ordinal) == true)
        {
            throw new ArgumentException("A cursor theme name cannot contain a NUL character.", nameof(name));
        }

        var theme = new LinuxCursorTheme(name, pixelSize);
        bool transferred = false;
        try
        {
            var arrow = theme.GetCursor(SystemCursor.Arrow);
            if (!arrow.IsSuccess)
            {
                return new(arrow.Error);
            }

            transferred = true;
            return new(theme);
        }
        catch (DllNotFoundException error)
        {
            return new(new PlatformException("The system cursor image library is unavailable.", error));
        }
        catch (EntryPointNotFoundException error)
        {
            return new(new PlatformException("The system cursor image API is unavailable.", error));
        }
        finally
        {
            if (!transferred)
            {
                theme.Dispose();
            }
        }
    }

    internal Result<nint, PlatformException> GetCursor(SystemCursor kind)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ReadOnlySpan<byte> name = LinuxCursorNames.Name(kind);
        if (_cursors[(int)kind] != 0)
        {
            return new(_cursors[(int)kind]);
        }

        nint cursor = Load(name);
        if (cursor == 0)
        {
            ReadOnlySpan<byte> legacy = LinuxCursorNames.LegacyName(kind);
            if (!legacy.IsEmpty) { cursor = Load(legacy); }
        }

        if (cursor == 0)
        {
            return new(new PlatformException("The cursor theme has no image for the requested shape."));
        }

        _cursors[(int)kind] = cursor;
        return new(cursor);
    }

    internal Result<LinuxCursorFrame, PlatformException> GetFrame(nint cursor, uint elapsedMilliseconds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var images = (XcursorImages*)cursor;
        if (images == null || images->Count <= 0 || images->Images == null)
        {
            return new(new PlatformException("The cursor theme returned an empty cursor."));
        }

        ulong duration = 0;
        for (int index = 0; index < images->Count; index++)
        {
            if (images->Images[index] == null)
            {
                return new(new PlatformException("The cursor theme returned an empty image."));
            }

            duration += images->Images[index]->Delay;
        }

        if (images->Count == 1)
        {
            duration = 0;
        }

        int selected = 0;
        ulong position = duration == 0 ? 0 : elapsedMilliseconds % duration;
        if (duration != 0)
        {
            for (int index = 0; index < images->Count; index++)
            {
                uint delay = images->Images[index]->Delay;
                if (position < delay)
                {
                    selected = index;
                    break;
                }

                position -= delay;
            }
        }

        XcursorImage* image = images->Images[selected];
        uint remaining = duration == 0 ? 0 : checked(image->Delay - (uint)position);
        return ReadFrame(image, remaining);
    }

    internal int FrameCount(nint cursor)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var images = (XcursorImages*)cursor;
        return images == null || images->Images == null ? 0 : Math.Max(0, images->Count);
    }

    internal Result<LinuxCursorFrame, PlatformException> FrameAt(nint cursor, int index)
    {
        if ((uint)index >= (uint)FrameCount(cursor)) { throw new ArgumentOutOfRangeException(nameof(index)); }
        var image = ((XcursorImages*)cursor)->Images[index];
        return ReadFrame(image, image == null ? 0 : image->Delay);
    }

    private static Result<LinuxCursorFrame, PlatformException> ReadFrame(XcursorImage* image, uint duration)
    {
        if (image == null || image->Pixels == null || image->Size == 0 || image->Width == 0 || image->Height == 0
            || (ulong)image->Width * image->Height > int.MaxValue / 4
            || image->HotSpotX >= image->Width || image->HotSpotY >= image->Height)
        {
            return new(new PlatformException("The cursor theme image cannot be represented as a bitmap."));
        }
        return new(new LinuxCursorFrame((nint)image->Pixels, new Size((int)image->Width, (int)image->Height), image->Size,
            new Point((int)image->HotSpotX, (int)image->HotSpotY), duration));
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            foreach (nint images in _cursors)
            {
                if (images != 0)
                {
                    XcursorNative.DestroyImages(images);
                }
            }
        }
    }

    private nint Load(ReadOnlySpan<byte> name)
    {
        fixed (byte* pointer = name)
        fixed (byte* theme = _name)
        {
            return XcursorNative.LoadImages(pointer, theme, _pixelSize);
        }
    }
}
