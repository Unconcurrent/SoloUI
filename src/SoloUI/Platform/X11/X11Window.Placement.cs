using System.Drawing;
using System.Runtime.InteropServices;

namespace SoloUI.Platform.X11;

internal sealed unsafe partial class X11Window
{
    private static Point? StartupPosition(WindowOptions options) =>
        options.StartupPlacement?.Position is { Coordinates: DesktopCoordinates.X11 } saved
            ? Point.Round(saved.Origin) : null;

    private void ApplyStartupPosition()
    {
        if (_startupPosition is not { } origin) { return; }
        if (!Capabilities.ProgrammaticPositioning) { _startupPosition = null; return; }
        var work = Platform.Desktop.DisplayBounds(origin);
        if (Configuration.SystemTitleBar && Platform.Desktop.WindowManager.Supports("_NET_FRAME_EXTENTS") &&
            TryReservedFrame(work, out var clientWork))
        {
            work = clientWork;
        }
        _startupPosition = null;
        var fitted = DesktopWindowPlacement.Fit(work, origin, Configuration.PixelSize);
        if (fitted.Size != (SizeF)Configuration.PixelSize)
        {
            RequestSize(new(fitted.Width / _scale, fitted.Height / _scale));
        }
        const uint staticGravityWithPosition = 10 | (1 << 8) | (1 << 9) | (1 << 12);
        _ = Platform.Desktop.WindowManager.SendRequest(Window, "_NET_MOVERESIZE_WINDOW", staticGravityWithPosition,
            unchecked((uint)(int)fitted.X), unchecked((uint)(int)fitted.Y));
    }

    private bool TryReservedFrame(Rectangle work, out Rectangle clientWork)
    {
        clientWork = work;
        var result = X11PropertyReply.Read(Connection, Window, Atoms["_NET_FRAME_EXTENTS"], 6, 16);
        if (!result.IsSuccess) { return false; }
        using var reply = result.Value;
        if (reply.Type != 6 || reply.Format != 32 || reply.Bytes.Length != 16) { return false; }
        var edges = MemoryMarshal.Cast<byte, uint>(reply.Bytes);
        if ((ulong)edges[0] + edges[1] >= (uint)work.Width || (ulong)edges[2] + edges[3] >= (uint)work.Height)
        {
            return false;
        }
        clientWork = Rectangle.FromLTRB(work.Left + (int)edges[0], work.Top + (int)edges[2],
            work.Right - (int)edges[1], work.Bottom - (int)edges[3]);
        return true;
    }
}
