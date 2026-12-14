using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed partial class WaylandToplevel
{
    private WaylandProxy? _backgroundEffect;
    private Size _blurSize;
    private bool _blurEnabled;

    internal bool ApplyBlur(WaylandProxy manager, bool enabled)
    {
        if (_blurEnabled == enabled) { return enabled; }
        if (enabled && _backgroundEffect is null)
        {
            if (!manager.IsBound) { return false; }
            Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
            arguments[0] = default;
            arguments[1].Pointer = _surface.Handle;
            nint handle = manager.Create((uint)ExtBackgroundEffectManagerV1Request.GetBackgroundEffect,
                Connection.Protocols.ExtBackgroundEffectSurfaceV1, arguments, 1);
            if (handle == 0) { return false; }
            _backgroundEffect = new WaylandProxy(Connection, this);
            _backgroundEffect.Bind(handle);
        }

        _blurEnabled = enabled;
        if (enabled)
        {
            if (_configured && !UpdateBlurRegion()) { _blurEnabled = false; return false; }
        }
        else
        {
            _blurSize = default;
            SetBlurRegion(0);
        }
        if (_shown && _configured)
        {
            // A blur-only change is committed without waiting for an unrelated pixel update.
            _surface.Send((uint)WlSurfaceRequest.Commit, []);
        }
        return _blurEnabled;
    }

    private bool UpdateBlurRegion()
    {
        if (_blurSize == _logicalSize) { return true; }
        WaylandArgument id = default;
        nint handle = _globals.Compositor.Create((uint)WlCompositorRequest.CreateRegion, Connection.Protocols.WlRegion,
            new ReadOnlySpan<WaylandArgument>(in id), _globals.Compositor.Version);
        if (handle == 0) { return false; }
        using var region = new WaylandProxy(Connection, this);
        region.Bind(handle);
        Span<WaylandArgument> rectangle = stackalloc WaylandArgument[4];
        rectangle[0].Signed = 0;
        rectangle[1].Signed = 0;
        rectangle[2].Signed = _logicalSize.Width;
        rectangle[3].Signed = _logicalSize.Height;
        region.Send((uint)WlRegionRequest.Add, rectangle);
        SetBlurRegion(handle);
        region.Destroy((uint)WlRegionRequest.Destroy);
        _blurSize = _logicalSize;
        return true;
    }

    private void SetBlurRegion(nint region)
    {
        WaylandArgument argument = default;
        argument.Pointer = region;
        _backgroundEffect?.Send((uint)ExtBackgroundEffectSurfaceV1Request.SetBlurRegion,
            new ReadOnlySpan<WaylandArgument>(in argument));
    }

    private void RetireBackdrop()
    {
        _backgroundEffect?.Destroy((uint)ExtBackgroundEffectSurfaceV1Request.Destroy);
        _backgroundEffect?.Dispose();
    }
}
