using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Input;

namespace SoloUI.Platform.Browser;

[SupportedOSPlatform("browser")]
internal sealed partial class BrowserPlatform
{
    private readonly (InputOrigin Origin, BrowserSurface? Surface)[] _origins = new (InputOrigin, BrowserSurface?)[32];
    private long _lastOrigin;
    private int _lastComposition;
    private Composition _composition;
    private int _lastClipboardKey;
    private ClipboardKeyGrant? _clipboardKey;

    internal void Activate(BrowserWindow window, bool active)
    {
        if (window == _active && !active)
        {
            _active = null;
            Enqueue(new(EventKind.Activation, window));
            return;
        }
        if (!active || window == _active) { return; }
        if (_active is { } previous)
        {
            Enqueue(new(EventKind.Activation, previous) { Recipient = window });
        }
        if (window.Placement is { } hosted) { hosted.Group.Activate(hosted); }
        _active = window;
        Enqueue(new(EventKind.Activation, window) { Flag = true });
    }

    private BrowserSurface KeyTarget(BrowserSurface surface) =>
        _grab is { Disposed: false } popup && popup.Window == surface.Window ? popup : surface.Window;

    private ClipboardRecipient? ClipboardRecipientFor(BrowserSurface source)
    {
        if (source.Disposed || KeyTarget(source).Events is not WindowHost { IsRouteSuspended: false } host ||
            !host.Root.HoldsKeyboard || host.Root.KeyboardRecipient is not { CanTakeInput: true } control ||
            control != host.Root.FocusedControl) { return null; }
        return new(host, control, control.Attachment, host.Root.FocusEpoch);
    }

    internal void ClipboardCommand(BrowserSurface surface, BrowserClipboardCommand command, string? text, int grant)
    {
        if (_pumping || Application is not { } app) { return; }
        ClipboardRecipient? captured;
        if (grant == 0)
        {
            captured = ClipboardRecipientFor(surface);
        }
        else if (_clipboardKey is { } key && key.Id == grant && key.Source == surface && key.Command == command)
        {
            captured = key.Recipient;
            _clipboardKey = null;
        }
        else { return; }

        if (captured is not { } recipient) { return; }
        // The browser event can supply clipboard data only while its handler is on the stack.
        app.Dispatcher.Post(async () =>
        {
            if (ClipboardRecipientFor(surface) != recipient) { return; }
            var result = await _services.InvokeClipboardEvent(recipient.Control, command, text);
            if (!result.IsSuccess) { await app.ReportBuiltInFailureAsync(recipient.Control, result.Error); }
        });
        Pump();
    }

    internal void Pointer(BrowserSurface surface, PointerInputKind kind, PointF point, PointerButton button,
        PointerButtons buttons, KeyModifiers modifiers, PointerDeviceKind device, bool outside)
    {
        if (kind == PointerInputKind.Down)
        {
            DismissOutside(surface, routedPress: true);
            Activate(surface.Window, true);
        }
        bool canGrab = kind == PointerInputKind.Down || kind == PointerInputKind.Move && surface is BrowserPopup { GrabsInput: true };
        Enqueue(new(EventKind.Pointer, surface)
        {
            Pointer = new(kind, point, button, buttons, modifiers, Time.GetTimestamp(),
                canGrab ? Remember(surface) : default, device, OutsideSurface: outside),
        });
    }

    internal void Touch(BrowserSurface surface, TouchInputKind kind, int contact, PointF point)
    {
        if (kind == TouchInputKind.Down)
        {
            DismissOutside(surface, routedPress: true);
            Activate(surface.Window, true);
        }
        Enqueue(new(EventKind.Touch, surface)
        {
            Touch = new(kind, new(0, contact), point, Time.GetTimestamp(),
                kind == TouchInputKind.Down ? Remember(surface) : default),
        });
    }

    internal int Key(BrowserSurface surface, Key key, Key physical, bool down, bool repeat, KeyModifiers modifiers,
        BrowserClipboardCommand? clipboard)
    {
        _clipboardKey = null;
        bool navigation = down && key is Input.Key.Up or Input.Key.Down or Input.Key.Left or Input.Key.Right
            or Input.Key.PageUp or Input.Key.PageDown or Input.Key.Home or Input.Key.End or Input.Key.Space;
        NativeKeyDefault? action = clipboard.HasValue || navigation ? new(clipboard.HasValue) : null;
        ClipboardRecipient? recipient = !clipboard.HasValue ? null : ClipboardRecipientFor(surface);
        var target = KeyTarget(surface);
        Enqueue(new(EventKind.Key, target)
        {
            Key = new(down, key, physical, modifiers, repeat, Time.GetTimestamp(), down ? Remember(target) : default,
                NativeDefault: action),
        });
        Pump();
        if (navigation) { return action is { Allowed: true } ? 0 : -1; }
        if (action is not { Allowed: true } || clipboard is not { } command ||
            recipient is not { } original || ClipboardRecipientFor(surface) != original) { return 0; }
        _clipboardKey = new(++_lastClipboardKey, surface, command, original);
        return _lastClipboardKey;
    }

    internal void Text(BrowserSurface surface, string text)
    {
        var target = KeyTarget(surface);
        if (!target.TextState.Enabled || text.Length == 0) { return; }
        target.Descriptions?.DeferEditor();
        Enqueue(new(EventKind.Text, target) { Revision = target.TextState.Revision, Text = text });
    }

    internal int BeginComposition(BrowserSurface surface)
    {
        Pump();
        var target = KeyTarget(surface);
        if (!target.TextState.Enabled ||
            target.Events.OpenTextDelivery(target.TextState.Revision) is not { } delivery) { return 0; }
        _composition = new(++_lastComposition, surface, target, delivery);
        return _composition.Id;
    }

    // An input method may compose over text the document already holds. The range names that text, which the
    // composition replaces; the sequence follows the revisions its own replacements publish.
    internal void ChangeComposition(BrowserSurface surface, int session, string text, bool end, int caret,
        TextInputRange? range)
    {
        var composition = _composition;
        if (session == 0 || composition.Id != session || composition.Surface != surface) { return; }
        if (end) { _composition = default; }
        var target = composition.Target;
        if (target.Disposed || target != KeyTarget(surface) || !target.TextState.Enabled || composition.Delivery.Retired ||
            range.HasValue && target.TextState.DocumentSelection is null)
        {
            _composition = default;
            composition.Delivery.Retire();
            return;
        }
        Enqueue(new(EventKind.Text, target)
        {
            Revision = target.TextState.Revision,
            Text = end ? text : string.Empty,
            Preedit = end ? string.Empty : text,
            Caret = end ? 0 : caret,
            Replacement = range is { } replaced ? new(replaced, end ? caret : 0) : null,
            Delivery = composition.Delivery,
            Flag = end,
        });
    }

    private InputOrigin Remember(BrowserSurface surface)
    {
        var origin = new InputOrigin(++_lastOrigin);
        _origins[(int)(origin.Token % _origins.Length)] = (origin, surface);
        return origin;
    }

    private bool CanGrab(BrowserSurface owner, InputOrigin origin) => origin.Token > 0 &&
        _origins[(int)(origin.Token % _origins.Length)] == (origin, owner);

    internal InputOrigin BeginSemanticOrigin(BrowserSurface surface, bool trusted) =>
        trusted ? Remember(surface) : new InputOrigin(-++_lastOrigin);

    internal void EndSemanticOrigin(BrowserSurface surface, InputOrigin origin)
    {
        if (origin.Token <= 0) { return; }
        int index = (int)(origin.Token % _origins.Length);
        if (_origins[index] == (origin, surface)) { _origins[index] = default; }
    }

    internal void DismissOutside(BrowserSurface? surface, bool routedPress = false)
    {
        // SoloUI sees this press on the same window, so it can resolve a trigger before closing its showing.
        while (_grab is { } popup && !IsWithin(surface, popup) && (!routedPress || surface?.Window != popup.Window))
        {
            _grab = popup.Owner as BrowserPopup;
            Enqueue(new(EventKind.Dismissed, popup));
        }
    }

    private static bool IsWithin(BrowserSurface? surface, BrowserPopup popup)
    {
        for (BrowserSurface? current = surface; current is not null; current = current.Owner)
        {
            if (current == popup) { return true; }
        }
        return false;
    }

    private readonly record struct Composition(
        int Id, BrowserSurface Surface, BrowserSurface Target, TextInputDeliverySequence Delivery);
    private readonly record struct ClipboardRecipient(WindowHost Host, Control Control, int Attachment, int Focus);
    private readonly record struct ClipboardKeyGrant(
        int Id, BrowserSurface Source, BrowserClipboardCommand Command, ClipboardRecipient Recipient);
}
