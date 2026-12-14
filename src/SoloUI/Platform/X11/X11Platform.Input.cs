using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Platform.X11;

internal sealed unsafe partial class X11Platform
{
    private readonly Dictionary<(ushort Device, uint Button), X11Surface> _pressed = [];
    private X11Surface? _keyboardFocus;
    internal uint ActiveWindowId => _keyboardFocus is X11Window window ? window.Window : 0;

    private void DispatchInput(nint nativeEvent)
    {
        byte* data = (byte*)nativeEvent;
        if ((data[0] & 0x80) != 0 || data[1] != Desktop.InputOpcode) { return; }
        ushort kind = *(ushort*)(data + 8);
        uint length = *(uint*)(data + 4);
        if (kind is 1 or 11) { RetireRemovedTouchDevices(); }
        if (kind is >= 18 and <= 20)
        {
            if (length >= 12) { DispatchTouch(data, kind); }
            return;
        }
        if (kind == 21)
        {
            if (length >= 4) { DispatchTouchOwnership(data); }
            return;
        }
        if (kind < 2 || kind > 10 || length < (kind <= 6 ? 12u : 6u)) { return; }
        if (FindSurface(*(uint*)(data + 24)) is not { Mapped: true, IsDisposed: false } surface) { return; }

        ushort device = *(ushort*)(data + 10);
        uint time = *(uint*)(data + 12);
        PointF root = new(*(int*)(data + 36) / 65536f, *(int*)(data + 40) / 65536f);
        float scale = surface.Configuration.Scale;
        PointF local = new(*(int*)(data + 44) / 65536f / scale, *(int*)(data + 48) / 65536f / scale);
        if (kind >= 9)
        {
            if (_popupGrab?.Devices.Keyboard != device && !Drag.OwnsToolboxKeyboard(device)) { Focus(surface, kind == 9); }
        }
        else if (kind <= 3)
        {
            if (Drag.OwnsToolboxKeyboard(device))
            {
                Drag.ToolboxKey(Desktop.Keyboard.Translate(nativeEvent, default));
            }
            else if (_popupGrab is { } grab && grab.Devices.Keyboard == device)
            {
                if (!grab.Dismissing)
                {
                    var popup = TopPopup(grab.Root);
                    var origin = Origins.Add(popup, device, time, root, 0, X11InputAuthority.Popup | X11InputAuthority.Activation);
                    DeliverKey(popup, nativeEvent, origin, grab.Root.Owner);
                }
            }
            else
            {
                var origin = Origins.Add(surface, device, time, root, 0,
                    X11InputAuthority.Popup | X11InputAuthority.SystemMenu | X11InputAuthority.Activation);
                DeliverKey(surface, nativeEvent, origin);
            }
        }
        else
        {
            DispatchPointer(data, kind, length, surface, device, time, root, local);
        }
        RecordEvent();
    }

    private void DispatchPointer(byte* data, ushort kind, uint length, X11Surface surface, ushort device, uint time,
        PointF root, PointF local)
    {
        uint detail = *(uint*)(data + 16);
        var devices = Desktop.PointerDevices;
        bool wheelButton = kind is 4 or 5 && detail is >= 4 and <= 7;
        ushort source = *(ushort*)(data + (kind <= 6 ? 56 : 16));
        var delta = (X: 0f, Y: 0f);
        uint flags = 0;
        if (kind <= 6)
        {
            Desktop.Keyboard.PointerModifiers((nint)data);
            flags = *(uint*)(data + 60);
            if (Desktop.Connection.DirectTouchAvailable && (flags & (1u << 16)) != 0 &&
                devices?.IsDirectTouch(source) == true) { return; }
            if (kind == 6 && devices is not null && length <= int.MaxValue / 4u)
            {
                delta = devices.Motion(source, new ReadOnlySpan<byte>(data + 84, ((int)length - 12) * 4),
                    *(ushort*)(data + 52), *(ushort*)(data + 54), *(uint*)(data + 32), time);
            }
            if (Drag.RoutePointer(device, kind, detail, root, time, Desktop.Keyboard.Modifiers)) { return; }
        }

        if (kind == 7) { devices?.Reenter(source); }
        else if (kind == 8) { devices?.Reset(source); }
        if (!RoutePopupPointer(device, kind, detail, root, wheelButton, ref surface, ref local,
            out var continuing, out bool outsideSurface)) { return; }

        var provenance = devices?.Kind(source) ?? PointerDeviceKind.Unknown;
        if (delta.X != 0 || delta.Y != 0) { DeliverWheel(surface, device, time, root, local, delta.X, delta.Y, provenance); }
        if (wheelButton)
        {
            DeliverLegacyWheel(surface, device, time, kind, detail, root, local, source, flags, provenance);
            return;
        }

        DeliverPointer(surface, device, time, kind, detail, root, local, continuing, provenance, outsideSurface);
    }

    private void Focus(X11Surface surface, bool entered)
    {
        if (entered)
        {
            if (ReferenceEquals(_keyboardFocus, surface)) { return; }
            if (_keyboardFocus is { IsDisposed: false } previous) { previous.Events.ActivationChanged(false); }
            _keyboardFocus = surface;
            UpdateInputMethodTarget();
            Desktop.Keyboard.ResetComposition();
            surface.Events.ActivationChanged(true);
        }
        else if (ReferenceEquals(_keyboardFocus, surface))
        {
            _keyboardFocus = null;
            UpdateInputMethodTarget();
            Desktop.Keyboard.ResetComposition();
            surface.Events.ActivationChanged(false);
        }
    }

    private void DeliverKey(X11Surface surface, nint nativeEvent, InputOrigin origin, X11Surface? receiver = null)
    {
        if (!ReferenceEquals(_keyboardFocus, receiver ?? surface)) { return; }
        var keyboard = Desktop.Keyboard;
        var input = keyboard.Translate(nativeEvent, origin);
        if (input.IsDown && input.Key == Key.Escape && Drag.CancelFrom(surface)) { return; }
        if (Desktop.InputMethod?.Forward(surface, input, nativeEvent) == true) { return; }
        RouteKey(receiver ?? surface, input, *(uint*)((byte*)nativeEvent + 16));
    }

    private void RouteKey(X11Surface receiver, in KeyInput input, uint code)
    {
        bool composition = false;
        var text = input.IsDown ? Desktop.Keyboard.PressText(code, out composition) : [];
        receiver.Events.KeyboardKey(WithComposition(input, composition));
        if (!text.IsEmpty) { receiver.Events.KeyboardText(text); }
    }

    private X11Surface? KeyboardTextSurface() => _popupGrab is { Dismissing: false } grab &&
        ReferenceEquals(_keyboardFocus, grab.Root.Owner) ? TopPopup(grab.Root) : _keyboardFocus;

    private void UpdateInputMethodTarget() => Desktop.InputMethod?.SetTarget(KeyboardTextSurface());

    private void UpdateInputMethod()
    {
        UpdateInputMethodTarget();
        Desktop.InputMethod?.Pump();
    }

    internal void ResumeImeKey(X11Surface surface, in KeyInput input, byte code, X11KeyboardModifiers modifiers,
        int revision, bool fallback, TextInputDeliverySequence? sequence = null)
    {
        if (!ReferenceEquals(KeyboardTextSurface(), surface) || surface.TextInput.Revision != revision) { return; }
        bool composition = false;
        var text = input.IsDown ? Desktop.Keyboard.ReturnedText(code, modifiers, out composition) : [];
        var resolved = WithComposition(input, composition);
        if (fallback) { surface.Events.KeyboardFallbackSnapshot(resolved, revision, text); }
        else { surface.Events.KeyboardInputSnapshot(resolved, revision, text, sequence); }
    }

    private static KeyInput WithComposition(in KeyInput input, bool composition) =>
        composition ? input with { TextKey = input.TextKey with { NativeComposition = true } } : input;

    internal void PublishIme(X11Surface surface, TextInputDeliverySequence sequence, ReadOnlySpan<char> committed,
        ReadOnlySpan<char> composition, int cursor)
    {
        if (!ReferenceEquals(KeyboardTextSurface(), surface) || surface.TextInput.Revision != sequence.Revision) { return; }
        var change = new TextInputChange(0, 0, cursor, cursor, sequence.Revision);
        surface.Events.KeyboardCompositionSequence(sequence, change, committed, composition);
    }

    private void DeliverLegacyWheel(X11Surface surface, ushort device, uint time, ushort kind, uint detail, PointF root,
        PointF local, ushort source, uint flags, PointerDeviceKind provenance)
    {
        if (kind != 4 || Desktop.PointerDevices?.SuppressLegacy(source, detail, flags, time) == true) { return; }
        var (x, y) = detail switch
        {
            4 => (0, -1),
            5 => (0, 1),
            6 => (-1, 0),
            _ => (1, 0),
        };
        DeliverWheel(surface, device, time, root, local, x, y, provenance);
    }

    private void DeliverWheel(X11Surface surface, ushort device, uint time, PointF root, PointF local,
        float x, float y, PointerDeviceKind provenance)
    {
        float lines = Desktop.Preferences.WheelLines;
        var origin = Origins.Add(surface, device, time, root, 0, X11InputAuthority.None);
        surface.Events.Wheel(new(local, x * lines, y * lines, WheelUnit.Lines,
            Desktop.Keyboard.Modifiers, Desktop.Clock.Timestamp(time), origin, provenance));
    }

    private void DeliverPointer(X11Surface surface, ushort device, uint time, ushort kind, uint detail, PointF root, PointF local,
        InputOrigin continuing, PointerDeviceKind provenance, bool outsideSurface)
    {
        long timestamp = Desktop.Clock.Timestamp(time);
        var modifiers = Desktop.Keyboard.Modifiers;
        var button = kind is 4 or 5 ? TranslateButton(detail) : PointerButton.None;
        if (kind is 4 or 5 && button == PointerButton.None) { return; }
        X11Surface? source = null;
        var authority = X11InputAuthority.None;
        if (kind == 4)
        {
            _pressed[(device, detail)] = surface;
            authority = X11InputAuthority.Popup | X11InputAuthority.MoveResize | X11InputAuthority.Drag
                | X11InputAuthority.SystemMenu | X11InputAuthority.Activation;
        }
        else if (kind == 5)
        {
            if (continuing != InputOrigin.None) { _pressed.TryGetValue((device, detail), out source); }
            ReleasePointerPress(device, detail);
            authority = X11InputAuthority.Popup | X11InputAuthority.SystemMenu | X11InputAuthority.Activation;
        }
        var originToken = authority == X11InputAuthority.None ? InputOrigin.None
            : Origins.Add(surface, device, time, root, detail, authority, held: kind == 4);
        var translated = kind switch
        {
            4 => PointerInputKind.Down,
            5 => PointerInputKind.Up,
            6 => PointerInputKind.Move,
            7 => PointerInputKind.Enter,
            _ => PointerInputKind.Leave,
        };
        PointerButtons buttons = PointerButtons.None;
        bool showingHasHeldButtons = false;
        bool sourceHasHeldButtons = false;
        foreach (var (press, owner) in _pressed)
        {
            if (press.Device != device) { continue; }
            var held = TranslateButton(press.Button);
            if (held != PointerButton.None) { buttons |= (PointerButtons)(1 << ((int)held - 1)); }
            showingHasHeldButtons |= ReferenceEquals(owner, surface);
            sourceHasHeldButtons |= ReferenceEquals(owner, source);
        }
        // A popup grab routes each press to its hit showing. Only those presses keep that showing's capture alive.
        bool? captureHasHeldButtons = kind == 5 && _popupGrab?.Devices.Pointer == device
            ? showingHasHeldButtons : null;
        surface.Events.Pointer(new(translated, local, button, buttons, modifiers, timestamp, originToken,
            DeviceKind: kind == 6 ? provenance : PointerDeviceKind.Unknown, ContinuingPress: continuing,
            OutsideSurface: outsideSurface, CaptureHasHeldButtons: captureHasHeldButtons,
            ContinuingPressHasHeldButtons: source is null ? null : sourceHasHeldButtons));
    }

    private static PointerButton TranslateButton(uint detail) => detail switch
    {
        1 => PointerButton.Left,
        2 => PointerButton.Middle,
        3 => PointerButton.Right,
        8 => PointerButton.Back,
        9 => PointerButton.Forward,
        _ => PointerButton.None,
    };

    private bool HasHeldPointerPress(X11Surface surface, ushort device)
    {
        foreach (var (key, owner) in _pressed)
        {
            if (key.Device == device && owner == surface) { return true; }
        }
        return false;
    }

    private void ReleasePointerPress(ushort device, uint button)
    {
        if (_pressed.Remove((device, button), out var owner)) { Origins.Release(owner, device, button); }
    }

    internal void ForgetInput(X11Surface surface)
    {
        Origins.Forget(surface);
        foreach (var press in _pressed.Where(pair => ReferenceEquals(pair.Value, surface)).Select(pair => pair.Key).ToArray())
        {
            _pressed.Remove(press);
        }
        if (ReferenceEquals(_keyboardFocus, surface))
        {
            _keyboardFocus = null;
            UpdateInputMethodTarget();
            Desktop.Keyboard.ResetComposition();
        }
    }

    internal void TextInputChanged(X11Surface surface)
    {
        UpdateInputMethodTarget();
        Desktop.InputMethod?.TextStateChanged(surface);
        if (ReferenceEquals(_keyboardFocus, surface) && !surface.TextInput.Enabled) { Desktop.Keyboard.ResetComposition(); }
    }

    internal Result<PlatformException> ReleaseNativePress(X11Origin origin)
    {
        if (origin.Surface is not X11Surface surface ||
            !_pressed.TryGetValue((origin.Device, origin.Button), out var owner) || !ReferenceEquals(owner, surface))
        {
            return new(new PlatformException("The original X11 pointer press has retired."));
        }
        var connection = Desktop.Connection;
        var result = connection.Check(XcbExtensions.UngrabInput(connection.Handle, origin.Timestamp, origin.Device));
        if (result.IsSuccess)
        {
            RetireDragPress(origin);
        }
        return result;
    }

    internal bool RetireDragPress(X11Origin origin)
    {
        if (origin.Surface is X11Surface surface &&
            _pressed.TryGetValue((origin.Device, origin.Button), out var owner) && ReferenceEquals(surface, owner))
        {
            ReleasePointerPress(origin.Device, origin.Button);
            return true;
        }
        return false;
    }
}
