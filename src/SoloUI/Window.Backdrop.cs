using SoloUI.Platform;

namespace SoloUI;

public partial class Window
{
    private WindowBackdrop _backdrop = WindowBackdrop.Opaque;
    private WindowBackdrop _effectiveBackdrop = WindowBackdrop.Opaque;
    private WindowBackdropSupport _backdropSupport;
    private readonly ValueChangeEvent<EventArgs> _backdropChanged;

    /// <summary>Gets or sets the requested opacity of the background and blur of the desktop behind it.</summary>
    public WindowBackdrop Backdrop
    {
        get => _backdrop;
        set
        {
            VerifyMutable();
            ArgumentOutOfRangeException.ThrowIfNegative(value.OpacityPercent);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value.OpacityPercent, 100);
            ArgumentOutOfRangeException.ThrowIfNegative(value.BlurPercent);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value.BlurPercent, 100);
            bool requestChanged = _backdrop != value;
            if (!requestChanged)
            {
                int expectedBlur = _backdropSupport.Blur == WindowBlurSupport.SystemPreset && value.BlurPercent > 0
                    ? 100 : value.BlurPercent;
                if (_effectiveBackdrop == (value with { BlurPercent = expectedBlur })) { return; }
            }
            _backdrop = value;
            RefreshBackdrop(requestChanged);
        }
    }

    /// <summary>Gets the backdrop capabilities of the current native showing.</summary>
    public WindowBackdropSupport BackdropSupport => Host?.Native is IPlatformWindow ? _backdropSupport : default;

    /// <summary>Gets the backdrop applied to the current native showing.</summary>
    public WindowBackdrop EffectiveBackdrop => Host?.Native is IPlatformWindow ? _effectiveBackdrop : WindowBackdrop.Opaque;

    internal event UIHandler<EventArgs> BackdropChanged
    {
        add => _backdropChanged.Add(value);
        remove => _backdropChanged.Remove(value);
    }

    internal void RefreshBackdrop(bool requestChanged = false)
    {
        if (Host is not { IsRetiring: false, Native: IPlatformWindow native } host) { return; }
        var effective = native.ApplyBackdrop(_backdrop);
        var support = native.BackdropSupport;
        if (!requestChanged && _effectiveBackdrop == effective && _backdropSupport == support) { return; }
        // Managed content can style itself from the request even when the native backdrop stays the same.
        bool repaint = requestChanged || _effectiveBackdrop.OpacityPercent != effective.OpacityPercent;
        _effectiveBackdrop = effective;
        _backdropSupport = support;
        if (repaint)
        {
            host.Frame.InvalidateBackdrop();
            OwnSurface.RequestFrame();
        }
        _backdropChanged.Raise(EventArgs.Empty);
    }
}
