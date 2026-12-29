using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using SoloUI.Input;

namespace SoloUI.Platform.Browser;

[SupportedOSPlatform("browser")]
internal static partial class BrowserInterop
{
    private const string _module = "soloui-browser";
    internal static BrowserPlatform? Current { get; set; }

    [JSImport("isAttached", _module)] internal static partial bool IsAttached();
    [JSImport("isDark", _module)] internal static partial bool IsDark();
    [JSImport("reserve", _module)] internal static partial bool Reserve(int id, string element);
    [JSImport("attach", _module)] internal static partial bool Attach(int id, int owner, bool popup, bool acceptsInput);
    [JSImport("show", _module)] internal static partial void Show(int id, string title, float width, float height);
    [JSImport("visible", _module)] internal static partial void Visible(int id, bool visible);
    [JSImport("title", _module)] internal static partial void Title(int id, string title);
    [JSImport("placeWindow", _module)]
    internal static partial void PlaceWindow(int id, float x, float y, float width, float height, bool visible, int slot,
        float left, float bottom, float available, byte[]? icon);
    [JSImport("stackWindow", _module)] internal static partial void StackWindow(int id, int index);

    [JSExport]
    internal static void RestoreWindow(int id)
    {
        if (Current?.Find(id) is BrowserWindow { Placement: { OnShelf: true } item }) { item.Restore(); }
        Current?.Pump();
    }
    [JSImport("place", _module)] internal static partial void Place(int id, float x, float y, float width, float height);
    [JSImport("block", _module)] internal static partial void Block(int id, bool blocked);
    [JSImport("modal", _module)] internal static partial void Modal(int id, bool modal);
    [JSImport("focus", _module)] internal static partial bool Focus(int id);
    [JSImport("cursor", _module)] internal static partial void Cursor(int id, string cursor);
    [JSImport("capture", _module)] internal static partial void Capture(int id, bool captured);
    [JSImport("beginTextDrag", _module)] internal static partial bool BeginTextDrag(int id);
    [JSImport("touchLifted", _module)] internal static partial void TouchLifted();
    [JSImport("textDragEffect", _module)] internal static partial void TextDragEffect(int id, bool accepted);
    [JSImport("dragImage", _module)]
    internal static partial void DragImage(int width, int height, nint address, int x, int y, float scale);
    [JSImport("endTextDrag", _module)] internal static partial void EndTextDrag(int id);
    [JSImport("textState", _module)]
    internal static partial void TextState(int id, bool enabled, bool password, float x, float y, int contentFocus);
    internal static unsafe void FillBytes(Span<byte> bytes, byte value)
    {
        fixed (byte* address = bytes) { FillBytes((nint)address, bytes.Length, value); }
    }
    [JSImport("fillBytes", _module)]
    private static partial void FillBytes(nint address, int length, int value);
    [JSImport("paint", _module)]
    internal static partial void Paint(int id, int width, int height, nint address, int x, int y, int damageWidth, int damageHeight);
    [JSImport("schedule", _module)] internal static partial void Schedule(double delay);
    [JSImport("retire", _module)] internal static partial void Retire(int id);
    [JSImport("detach", _module)] internal static partial void Detach();
    [JSImport("openUrl", _module)] internal static partial bool OpenUrl(string url);
    [JSImport("offerClipboardEvent", _module)] internal static partial bool OfferClipboardEvent(string text);
    [JSImport("clipboardRequest", _module)]
    internal static partial void ClipboardRequest(int id, string text, bool write,
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.String>>] Action<int, string> reply);
    [JSImport("documentRequest", _module)]
    internal static partial void DocumentRequest(int id, bool save, string name, string text,
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.String, JSType.String>>] Action<int, string, string> reply);
    [JSImport("presentPdf", _module)]
    internal static partial bool PresentPdf(int id, string name, bool download, nint bytes, int length);

    [JSExport]
    internal static void Tick() => Current?.Pump();

    [JSExport]
    internal static void Resize(int id, float width, float height, float scale)
    {
        var platform = Current;
        if (platform?.Find(id) is not BrowserWindow window) { return; }
        platform.Resize(window, new(width, height), scale);
    }

    [JSExport]
    internal static void SetAppearance(bool dark) => Current?.SetAppearance(dark);

    [JSExport]
    internal static void Activate(int id, bool active)
    {
        var platform = Current;
        if (platform?.Find(id) is { } surface) { platform.Activate(surface.Window, active); }
    }

    [JSExport]
    internal static void OutsidePointer()
    {
        var platform = Current;
        platform?.DismissOutside(null);
    }

    [JSExport]
    internal static void Pointer(int id, int kind, float x, float y, int button, int buttons, int modifiers, int device, bool outside)
    {
        var platform = Current;
        if (platform?.Find(id) is not { } surface) { return; }
        platform.Pointer(surface, (PointerInputKind)kind, new(x, y), (PointerButton)button, (PointerButtons)buttons,
            (KeyModifiers)modifiers, (PointerDeviceKind)device, outside);
        platform.Pump();
    }

    [JSExport]
    internal static void CaptureLost(int id)
    {
        var platform = Current;
        if (platform?.Find(id) is { } surface) { platform.Enqueue(new(BrowserPlatform.EventKind.CaptureLost, surface)); }
    }

    [JSExport]
    internal static void TextDrag(int source, int target, float x, float y, int modifiers, int phase)
    {
        var platform = Current;
        if (platform is null) { return; }
        if (phase == 2)
        {
            platform.CancelTextDrag(source);
            platform.Pump();
        }
        else { platform.RouteTextDrag(source, target, new(x, y), (KeyModifiers)modifiers, release: phase == 1); }
    }

    [JSExport]
    internal static bool ClaimsTouch(int id, float x, float y) =>
        Current?.Find(id)?.Events is WindowHost host && host.Root.Router.ClaimsBrowserTouch(new(x, y));

    [JSExport]
    internal static void Touch(int id, int kind, int contact, float x, float y)
    {
        var platform = Current;
        if (platform?.Find(id) is not { } surface) { return; }
        platform.Touch(surface, (TouchInputKind)kind, contact, new(x, y));
        platform.Pump();
    }

    [JSImport("scrollParent", _module)]
    internal static partial int ScrollParent(int id, float dx, float dy, int unit, bool touch);

    [JSExport]
    internal static bool Wheel(int id, float x, float y, float dx, float dy, int unit, int modifiers) =>
        Current?.Find(id)?.Wheel(new(x, y), dx, dy, (WheelUnit)unit, (KeyModifiers)modifiers) == true;

    [JSExport]
    internal static int KeyEvent(int id, string name, string physical, bool down, bool repeat, int modifiers, int clipboard)
    {
        var platform = Current;
        if (platform?.Find(id) is not { } surface || !Enum.TryParse<Key>(name, out var key)) { return 0; }
        var physicalKey = Enum.TryParse<Key>(physical, out var parsed) ? parsed : Key.None;
        var transfer = down && clipboard is >= 0 and <= 2 ? (BrowserClipboardCommand?)clipboard : null;
        return platform.Key(surface, key, physicalKey, down, repeat, (KeyModifiers)modifiers, transfer);
    }

    [JSExport]
    internal static void Text(int id, string text)
    {
        var platform = Current;
        if (platform?.Find(id) is not { } surface) { return; }
        platform.Text(surface, text);
        platform.Pump();
    }

    [JSExport]
    internal static void ClipboardEvent(int id, int kind, string? text, int grant)
    {
        var platform = Current;
        if (platform?.Find(id) is { } surface)
        {
            platform.ClipboardCommand(surface, (BrowserClipboardCommand)kind, text, grant);
        }
    }

    [JSExport]
    internal static int BeginComposition(int id)
    {
        var platform = Current;
        return platform?.Find(id) is { } surface ? platform.BeginComposition(surface) : 0;
    }

    [JSExport]
    internal static void Composition(int id, int session, string text, bool end, int caret, int start, int length)
    {
        var platform = Current;
        if (platform?.Find(id) is not { } surface || caret < 0 || caret > text.Length || length < 0 ||
            start > int.MaxValue - length) { return; }
        platform.ChangeComposition(surface, session, text, end, caret, start < 0 ? null : new(start, length));
        platform.Pump();
    }
}
