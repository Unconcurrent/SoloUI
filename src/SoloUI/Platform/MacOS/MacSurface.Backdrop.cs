using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal abstract partial class MacSurface
{
    private const int _maximumBlurRadius = 60;
    private nint _blurView;
    private bool _radiusBlurSupported;
    private int _appliedRadius;

    public WindowBackdropSupport BackdropSupport => new(Transparency: true,
        _radiusBlurSupported ? WindowBlurSupport.Adjustable : WindowBlurSupport.SystemPreset);

    protected void InitializeBackdrop(WindowBackdrop requested)
    {
        _radiusBlurSupported = MacWindowServerBlur.TrySetRadius(Get(NativeWindow, Selector("windowNumber")), 0);
        ApplyBackdrop(requested);
    }

    public WindowBackdrop ApplyBackdrop(WindowBackdrop requested)
    {
        using var scope = new MacAutoreleasePool();
        bool translucent = requested.OpacityPercent < 100;
        if (translucent || requested.BlurPercent > 0) { SetClearBacking(true); }
        int effectiveBlur = ApplyBlur(requested.BlurPercent);
        SetClearBacking(translucent || effectiveBlur > 0);
        return requested with { BlurPercent = effectiveBlur };
    }

    private int ApplyBlur(int percent)
    {
        if (_radiusBlurSupported)
        {
            int radius = percent == 0 ? 0 : Math.Max(1, (percent * _maximumBlurRadius + 50) / 100);
            if (radius == _appliedRadius || MacWindowServerBlur.TrySetRadius(Get(NativeWindow, Selector("windowNumber")), radius))
            {
                _appliedRadius = radius;
            }
            else if (_appliedRadius == 0)
            {
                _radiusBlurSupported = false;
            }
            if (_radiusBlurSupported) { return (_appliedRadius * 100 + _maximumBlurRadius / 2) / _maximumBlurRadius; }
        }
        return SetSystemBlur(percent > 0) ? 100 : 0;
    }

    private void SetClearBacking(bool clear)
    {
        bool isClear = Boolean(NativeWindow, Selector("isOpaque")) == 0;
        if (isClear == clear) { return; }
        var color = Get(Class("NSColor"), Selector(clear ? "clearColor" : "windowBackgroundColor"));
        Send(NativeWindow, Selector("setBackgroundColor:"), color);
        Send(NativeWindow, Selector("setOpaque:"), clear ? (byte)0 : (byte)1);
        Send(NativeWindow, Selector("invalidateShadow"));
    }

    private bool SetSystemBlur(bool enabled)
    {
        if (!enabled)
        {
            if (_blurView != 0)
            {
                Send(_blurView, Selector("removeFromSuperview"));
                _blurView = 0;
            }
            return false;
        }
        if (_blurView != 0) { return true; }

        var host = Get(NativeWindow, Selector("contentView"));
        var bounds = Rect(host, Selector("bounds"));
        nint effect = Get(Get(Class("NSVisualEffectView"), Selector("alloc")), Selector("initWithFrame:"), bounds);
        if (effect == 0) { return false; }
        try
        {
            const int behindWindow = 0;
            const int hudMaterial = 13;
            const int active = 1;
            const int below = -1;
            Send(effect, Selector("setBlendingMode:"), (nint)behindWindow);
            Send(effect, Selector("setMaterial:"), (nint)hudMaterial);
            Send(effect, Selector("setState:"), (nint)active);
            MacSurfaceNative.SizeWithParent(effect);
            Send(host, Selector("addSubview:positioned:relativeTo:"), effect, (nint)below, ContentView);
            _blurView = effect;
            return true;
        }
        finally { Send(effect, Selector("release")); }
    }
}
