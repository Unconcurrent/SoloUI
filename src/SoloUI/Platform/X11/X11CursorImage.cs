using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Drawing;

namespace SoloUI.Platform.X11;

// Native picture resources only upload managed premultiplied pixels. All image
// resizing remains in the shared managed BitmapResampling implementation.
[SupportedOSPlatform("linux")]
internal static unsafe class X11CursorImage
{
    internal static Result<uint, PlatformException> FindFormat(X11Connection connection)
    {
        nint reply = XcbCursorNative.FormatsReply(connection.Handle, XcbCursorNative.Formats(connection.Handle), out nint error);
        try
        {
            if (error != 0)
            {
                return new(X11Connection.ProtocolFailure(error));
            }

            if (reply != 0)
            {
                for (var format = XcbCursorNative.FormatIterator(reply); format.Remaining > 0;
                    XcbCursorNative.NextFormat(ref format))
                {
                    if (IsArgbFormat(format.Data)) { return new(*(uint*)format.Data); }
                }
            }

            return new(new PlatformException("The X11 display has no ARGB32 cursor picture format."));
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }
    }

    internal static bool IsArgbFormat(nint format)
    {
        byte* data = (byte*)format;
        ushort* direct = (ushort*)(data + 8);
        return data[4] == 1 && data[5] == 32 && direct[0] == 16 && direct[1] == 255
            && direct[2] == 8 && direct[3] == 255 && direct[4] == 0 && direct[5] == 255
            && direct[6] == 24 && direct[7] == 255;
    }

    internal static Result<uint, PlatformException> Create(X11Connection connection, uint format,
        ReadOnlySpan<byte> source, Size sourceSize, SizeF logicalSize, PointF logicalHotSpot, float scale)
    {
        int width = Math.Max(1, LayoutRounding.PhysicalEdge(logicalSize.Width, scale));
        int height = Math.Max(1, LayoutRounding.PhysicalEdge(logicalSize.Height, scale));
        int hotX = Math.Max(0, LayoutRounding.PhysicalEdge(logicalHotSpot.X, scale));
        int hotY = Math.Max(0, LayoutRounding.PhysicalEdge(logicalHotSpot.Y, scale));
        int paddedWidth = Math.Max(width, checked(hotX + 1));
        int paddedHeight = Math.Max(height, checked(hotY + 1));
        if (paddedWidth > short.MaxValue || paddedHeight > short.MaxValue)
        {
            return new(new PlatformException("The X11 cursor is outside native image limits."));
        }

        using var content = BitmapResampling.Resize(source, sourceSize.Width, sourceSize.Height, width, height);
        byte[] padded = new byte[Bitmap.GetPixelLength(paddedWidth, paddedHeight)];
        for (int row = 0; row < height; row++)
        {
            content.Pixels.Slice(row * width * 4, width * 4).CopyTo(padded.AsSpan(row * paddedWidth * 4, width * 4));
        }

        return Upload(connection, format, padded, paddedWidth, paddedHeight, hotX, hotY);
    }

    private static Result<uint, PlatformException> Upload(X11Connection connection, uint format,
        ReadOnlySpan<byte> pixels, int width, int height, int hotX, int hotY)
    {
        uint pixmap = 0;
        uint graphics = 0;
        uint picture = 0;
        uint cursor = 0;
        bool transferred = false;
        try
        {
            uint createdPixmap = connection.NewId();
            var created = connection.Check(XcbCursorNative.Pixmap(connection.Handle, 32, createdPixmap,
                connection.Screen.Root, (ushort)width, (ushort)height));
            if (!created.IsSuccess)
            {
                return new(created.Error);
            }

            pixmap = createdPixmap;
            uint createdGraphics = connection.NewId();
            var context = connection.Check(XcbWindowNative.CreateGraphics(connection.Handle, createdGraphics, pixmap, 0, null));
            if (!context.IsSuccess)
            {
                return new(context.Error);
            }

            graphics = createdGraphics;
            int stride = width * 4;
            int maximum = (int)Math.Min(int.MaxValue, XcbNative.MaximumRequestLength(connection.Handle) * 4L - 64);
            if (stride > maximum)
            {
                return new(new PlatformException("The X11 request limit cannot hold the cursor image row."));
            }

            int rows = maximum / stride;
            for (int first = 0; first < height; first += rows)
            {
                int count = Math.Min(rows, height - first);
                fixed (byte* pointer = pixels)
                {
                    _ = XcbWindowNative.PutImage(connection.Handle, 2, pixmap, graphics, (ushort)width,
                        (ushort)count, 0, (short)first, 0, 32, (uint)(stride * count), pointer + first * stride);
                }
            }

            uint createdPicture = connection.NewId();
            var rendered = connection.Check(XcbCursorNative.Picture(connection.Handle, createdPicture, pixmap, format, 0, null));
            if (!rendered.IsSuccess)
            {
                return new(rendered.Error);
            }

            picture = createdPicture;
            uint createdCursor = connection.NewId();
            var pointed = connection.Check(XcbCursorNative.Cursor(connection.Handle, createdCursor, picture, (ushort)hotX, (ushort)hotY));
            if (!pointed.IsSuccess)
            {
                return new(pointed.Error);
            }

            cursor = createdCursor;
            transferred = true;
            return new(cursor);
        }
        finally
        {
            if (!transferred && cursor != 0)
            {
                _ = XcbCursorNative.FreeCursor(connection.Handle, cursor);
            }

            if (picture != 0)
            {
                _ = XcbCursorNative.FreePicture(connection.Handle, picture);
            }

            if (graphics != 0)
            {
                _ = XcbWindowNative.FreeGraphics(connection.Handle, graphics);
            }

            if (pixmap != 0)
            {
                _ = XcbCursorNative.FreePixmap(connection.Handle, pixmap);
            }
        }
    }
}
