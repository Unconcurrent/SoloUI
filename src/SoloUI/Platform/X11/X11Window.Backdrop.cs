using System.Runtime.Versioning;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class X11Window
{
    private bool _blurApplied;

    private bool HasAlphaVisual => Platform.Desktop.Backdrop.Visual == Visual;

    public WindowBackdropSupport BackdropSupport
    {
        get
        {
            var desktop = Platform.Desktop.Backdrop;
            return new(desktop.Compositing, desktop.Blur ? WindowBlurSupport.SystemPreset : WindowBlurSupport.Unavailable,
                desktop.Compositing && !HasAlphaVisual);
        }
    }

    public WindowBackdrop ApplyBackdrop(WindowBackdrop requested)
    {
        var desktop = Platform.Desktop.Backdrop;
        bool blur = desktop.Blur && requested.BlurPercent != 0;
        if (blur != _blurApplied)
        {
            var atom = Atoms[X11Backdrop.BlurAtom];
            if (blur)
            {
                // The compositor interprets this single CARDINAL as the full window.
                uint wholeWindow = 0;
                _blurApplied = Connection.Check(XcbWindowNative.SetPropertyChecked(Connection.Handle, 0, Window, atom,
                    6, 32, 1, &wholeWindow)).IsSuccess;
            }
            else
            {
                _ = XcbWindowNative.DeleteProperty(Connection.Handle, Window, atom);
                _blurApplied = false;
            }
        }
        return new(desktop.Compositing && HasAlphaVisual ? requested.OpacityPercent : 100, _blurApplied ? 100 : 0);
    }
}
