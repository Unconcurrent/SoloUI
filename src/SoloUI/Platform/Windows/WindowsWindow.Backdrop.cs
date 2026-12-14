namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsWindow
{
    private WindowsBackdropPresentation? _backdropPresentation;
    private bool _compositionInvalid;
    private bool _backdropUnavailable;
    private bool _usesDwmBackdrop;
    private bool _blurSupported;
    private bool? _blurApplied;

    protected override bool PresentsWithComposition => _backdropPresentation is not null || _compositionInvalid;

    internal static bool CanCompositeBackdrop => OperatingSystem.IsWindowsVersionAtLeast(10) &&
        Win32.DwmIsCompositionEnabled(out int enabled) >= 0 && enabled != 0;

    internal bool InitializeBackdrop(bool requestedComposition, bool transparencyUnavailable = false)
    {
        if (requestedComposition)
        {
            _backdropPresentation = WindowsBackdropPresentation.TryCreate(Handle);
            if (_backdropPresentation is null) { return false; }
        }
        _backdropUnavailable = transparencyUnavailable;
        const uint systemBackdropType = 38;
        _usesDwmBackdrop = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) &&
            Win32.DwmGetWindowAttribute(Handle, systemBackdropType, out _, sizeof(uint)) >= 0;
        return true;
    }

    public WindowBackdropSupport BackdropSupport
    {
        get
        {
            bool opacity = !_backdropUnavailable && CanCompositeBackdrop;
            return new(opacity, _blurSupported ? WindowBlurSupport.SystemPreset : WindowBlurSupport.Unavailable,
                opacity && _backdropPresentation is null);
        }
    }

    public WindowBackdrop ApplyBackdrop(WindowBackdrop requested)
    {
        bool canComposite = CanCompositeBackdrop;
        _blurSupported = _usesDwmBackdrop || (canComposite && WindowsAcrylic.IsAvailable && WindowsAppearance.AllowsTransparency());
        bool blur = _blurSupported && requested.BlurPercent > 0;
        if (_blurApplied != blur && (_usesDwmBackdrop || blur || _blurApplied == true))
        {
            if (SetBackdropMaterial(blur)) { _blurApplied = blur; }
            else { _blurSupported = false; }
        }
        bool transparent = _backdropPresentation is not null && canComposite;
        return new(transparent ? requested.OpacityPercent : 100, _blurApplied == true ? 100 : 0);
    }

    private bool SetBackdropMaterial(bool enabled)
    {
        if (!_usesDwmBackdrop) { return WindowsAcrylic.Apply(Handle, enabled); }
        const uint systemBackdropType = 38;
        int material = enabled ? 3 : 1; // Desktop Acrylic or explicit no material.
        return Win32.DwmSetWindowIntAttribute(Handle, systemBackdropType, in material, sizeof(int)) >= 0;
    }

    public override bool TryPresent(PresentationTracker presentation, ReadOnlySpan<byte> pixels)
    {
        if (_backdropPresentation is not { } composed)
        {
            return !_compositionInvalid && base.TryPresent(presentation, pixels);
        }
        bool observeCommit = TerminalCyclesTrace.Log.IsEnabled() && !presentation.ChangedSinceLastPresent.IsEmpty;
        if (!_compositionInvalid && composed.Present(presentation, pixels, TransparentCaption))
        {
            if (observeCommit) { NoteCyclesNative(presentation, route: 2); }
            return true;
        }

        _compositionInvalid = true;
        ReleaseBackdrop();
        _backdropPresentation = WindowsBackdropPresentation.TryCreate(Handle);
        if (_backdropPresentation is { } replacement && replacement.Present(presentation, pixels, TransparentCaption))
        {
            _compositionInvalid = false;
            if (observeCommit) { NoteCyclesNative(presentation, route: 2); }
            return true;
        }

        ReleaseBackdrop();
        Platform.ReportDisplayFailure(new PlatformException("Windows could not restore DirectComposition presentation."));
        return false;
    }

    protected override void ValidateComposition()
    {
        if (_compositionInvalid || _backdropPresentation is not { } composed || composed.IsDeviceValid()) { return; }

        // DirectComposition reports device loss through WM_PAINT even when the app has nothing to repaint.
        _compositionInvalid = true;
        Events.NativeContentLost();
        Platform.Wake();
    }

    internal void ReleaseBackdrop()
    {
        _backdropPresentation?.Dispose();
        _backdropPresentation = null;
    }
}
