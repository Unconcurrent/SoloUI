using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed unsafe class X11WindowResources(X11Connection connection, uint window, uint graphics,
    uint colormap, X11Visual visual) : IDisposable
{
    private bool _disposed;

    internal uint Window { get; } = window;

    internal uint Graphics { get; } = graphics;

    internal X11Visual Visual { get; } = visual;

    internal bool Destroyed { get; set; }

    internal static Result<X11WindowResources, PlatformException> Create(X11Connection connection, Size size, bool popup,
        bool selectsInput = true, X11Visual? selectedVisual = null)
    {
        var chosen = selectedVisual is { } visualRequest
            ? new Result<X11Visual, PlatformException>(visualRequest) : X11Visual.Find(connection, alpha: popup);
        if (!chosen.IsSuccess)
        {
            return new(chosen.Error);
        }

        uint window = 0;
        uint graphics = 0;
        uint colormap = 0;
        bool transferred = false;
        try
        {
            uint visual = chosen.Value.Id;
            if (visual != connection.Screen.RootVisual)
            {
                colormap = connection.NewId();
                var created = connection.Check(XcbWindowNative.CreateColormap(connection.Handle, 0,
                    colormap, connection.Screen.Root, visual));
                if (!created.IsSuccess)
                {
                    colormap = 0;
                    return new(created.Error);
                }
            }

            uint mask = (1 << 1) | (1 << 3) | (1 << 9) | (1 << 11) | (1 << 13);
            uint* values = stackalloc uint[6];
            values[0] = 0;
            values[1] = 0;
            int attribute = 2;
            if (!popup)
            {
                // Retain the client overlap until the newly sized frame is uploaded.
                mask |= 1 << 4; // CWBitGravity
                values[attribute++] = 1; // NorthWestGravity
            }
            values[attribute++] = popup ? 1u : 0;
            values[attribute++] = 32768 | 131072 | 4194304;
            values[attribute] = colormap == 0 ? connection.Screen.DefaultColormap : colormap;
            window = connection.NewId();
            var native = connection.Check(XcbWindowNative.Create(connection.Handle, chosen.Value.Depth,
                window, connection.Screen.Root, 0, 0, checked((ushort)size.Width), checked((ushort)size.Height),
                0, 1, visual, mask, values));
            if (!native.IsSuccess)
            {
                window = 0;
                return new(native.Error);
            }

            uint exposures = 0;
            graphics = connection.NewId();
            var context = connection.Check(XcbWindowNative.CreateGraphics(connection.Handle, graphics, window, 1 << 16, &exposures));
            if (!context.IsSuccess)
            {
                graphics = 0;
                return new(context.Error);
            }

            if (selectsInput)
            {
                var selected = X11Extensions.SelectInput(connection, window);
                if (!selected.IsSuccess) { return new(selected.Error); }
            }

            var resources = new X11WindowResources(connection, window, graphics, colormap, chosen.Value);
            transferred = true;
            return new(resources);
        }
        finally
        {
            if (!transferred)
            {
                if (graphics != 0)
                {
                    _ = XcbWindowNative.FreeGraphics(connection.Handle, graphics);
                }

                if (window != 0)
                {
                    _ = XcbWindowNative.Destroy(connection.Handle, window);
                }

                if (colormap != 0)
                {
                    _ = XcbWindowNative.FreeColormap(connection.Handle, colormap);
                }
            }
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _ = XcbWindowNative.FreeGraphics(connection.Handle, Graphics);
            if (!Destroyed)
            {
                _ = XcbWindowNative.Destroy(connection.Handle, Window);
            }

            if (colormap != 0)
            {
                _ = XcbWindowNative.FreeColormap(connection.Handle, colormap);
            }
        }
    }
}
