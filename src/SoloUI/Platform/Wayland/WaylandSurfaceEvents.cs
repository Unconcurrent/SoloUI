using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Wayland;

// Counts recorded native work so Wait never blocks after delivering immediate
// readiness. Payload ownership and routing remain with the framework sink.
[SupportedOSPlatform("linux")]
internal sealed class WaylandSurfaceEvents(WaylandPlatform platform, ISurfaceEvents target) : ISurfaceEvents
{
    internal WindowHost? ToolboxHost => target as WindowHost;

    internal Action? BeforeConfiguration { get; set; }

    internal Func<RectangleF, RectangleF>? TranslatePlacement { get; set; }

    public void Configured(in SurfaceConfiguration configuration)
    {
        BeforeConfiguration?.Invoke();
        platform.RecordEvent();
        target.Configured(configuration);
    }

    public void BackdropChanged()
    {
        platform.RecordEvent();
        target.BackdropChanged();
    }

    public void NativeContentLost()
    {
        platform.RecordEvent();
        target.NativeContentLost();
    }

    public void CloseRequested()
    {
        platform.RecordEvent();
        target.CloseRequested();
    }

    public void ActivationChanged(bool active)
    {
        platform.RecordEvent();
        target.ActivationChanged(active);
    }

    public void FrameReady()
    {
        platform.RecordEvent();
        target.FrameReady();
    }

    public void PresentationAvailable()
    {
        platform.RecordEvent();
        target.PresentationAvailable();
    }

    public void Pointer(in PointerInput input)
    {
        platform.RecordEvent();
        target.Pointer(input);
    }

    public void PointerCaptureLost()
    {
        platform.RecordEvent();
        target.PointerCaptureLost();
    }

    public void Touch(in TouchInput input)
    {
        platform.RecordEvent();
        target.Touch(in input);
    }

    public void Wheel(in WheelInput input)
    {
        platform.RecordEvent();
        target.Wheel(input);
    }

    public void Key(in KeyInput input) => Key(input, []);

    public void Key(in KeyInput input, ReadOnlySpan<char> text)
    {
        platform.RecordEvent();
        target.Key(input, text);
    }

    public void KeyboardKey(in KeyInput input)
    {
        platform.RecordEvent();
        target.KeyboardKey(input);
    }

    public void KeyboardText(ReadOnlySpan<char> text)
    {
        platform.RecordEvent();
        target.KeyboardText(text);
    }

    public void KeyboardComposition(in TextInputChange change, ReadOnlySpan<char> committed, ReadOnlySpan<char> composition)
    {
        platform.RecordEvent();
        target.KeyboardComposition(change, committed, composition);
    }

    public void TextInput(in TextInputChange change, ReadOnlySpan<char> committed, ReadOnlySpan<char> composition)
    {
        platform.RecordEvent();
        target.TextInput(change, committed, composition);
    }

    public void Drag(in DragInput input)
    {
        platform.RecordEvent();
        target.Drag(input);
    }

    public void Placed(RectangleF bounds)
    {
        platform.RecordEvent();
        target.Placed(TranslatePlacement is { } translate ? translate(bounds) : bounds);
    }

    public void Dismissed(PlatformException? refusal = null)
    {
        platform.RecordEvent();
        target.Dismissed(refusal);
    }
}
