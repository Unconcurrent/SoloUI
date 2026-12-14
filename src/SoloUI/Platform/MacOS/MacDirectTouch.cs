using System.Drawing;
using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal abstract partial class MacSurface
{
    private List<DirectContact>? _directContacts;
    private long _touchId;
    private readonly record struct DirectContact(nint Identity, TouchKey Key, PointF Position);

    internal int ReadDirectTouches(nint nativeEvent, TouchInputKind kind, nuint phase)
    {
        if (!_shown || TopLevel is MacWindow { IsModalBlocked: true }) { return 0; }
        nint touches = Get(nativeEvent, Selector("touchesMatchingPhase:inView:"), phase, ContentView);
        nint objects = Get(touches, Selector("objectEnumerator"));
        long time = Platform.EventTimestamp(nativeEvent);
        while (Get(objects, Selector("nextObject")) is var touch && touch != 0)
        {
            if (Get(touch, Selector("type")) != 0) { continue; }
            nint identity = Get(touch, Selector("identity"));
            if (identity == 0) { continue; }
            var location = Point(touch, Selector("locationInView:"), (nint)0);
            var point = LocalPoint(location);
            var contacts = _directContacts ??= [];
            int index = contacts.FindIndex(contact => Boolean(contact.Identity, Selector("isEqual:"), identity) != 0);
            if (kind == TouchInputKind.Down)
            {
                if (index >= 0) { continue; }
                var key = new TouchKey(Get(touch, Selector("device")), ++_touchId);
                contacts.Add(new(Get(identity, Selector("retain")), key, point));
                Events.Touch(new(kind, key, point, time, Platform.RememberInput(this)));
            }
            else if (index >= 0)
            {
                var existing = contacts[index];
                if (kind == TouchInputKind.Move) { contacts[index] = existing with { Position = point }; }
                else
                {
                    contacts.RemoveAt(index);
                    Send(existing.Identity, Selector("release"));
                }
                Events.Touch(new(kind, existing.Key, point, time, default));
            }
        }
        return _directContacts?.Count ?? 0;
    }

    private void RetireDirectTouches()
    {
        if (_directContacts is not { Count: > 0 } contacts) { return; }
        foreach (var contact in contacts)
        {
            Send(contact.Identity, Selector("release"));
            Events.Touch(new(TouchInputKind.Cancel, contact.Key, contact.Position, Platform.Time.GetTimestamp(), default));
        }
        contacts.Clear();
    }
}

internal static unsafe class MacDirectTouchRecognizer
{
    private static nint _type;

    internal static void Install(nint view)
    {
        if (Boolean(Class("NSTouch"), Selector("instancesRespondToSelector:"), Selector("locationInView:")) == 0) { return; }
        if (_type == 0 && !Register()) { return; }
        nint recognizer = Get(Get(_type, Selector("alloc")), Selector("initWithTarget:action:"), (nuint)0, 0);
        if (recognizer == 0) { return; }
        Send(recognizer, Selector("setAllowedTouchTypes:"), (nint)1);
        Send(view, Selector("addGestureRecognizer:"), recognizer);
        Send(recognizer, Selector("release"));
    }

    private static bool Register()
    {
        nint type = AllocateClass(Class("NSGestureRecognizer"), "SoloUIDirectTouchRecognizer", 0);
        if (type == 0) { return false; }
        if (AddMethod(type, Selector("touchesBeganWithEvent:"), (nint)(delegate* unmanaged<nint, nint, nint, void>)&Down, "v@:@") == 0 ||
            AddMethod(type, Selector("touchesMovedWithEvent:"), (nint)(delegate* unmanaged<nint, nint, nint, void>)&Move, "v@:@") == 0 ||
            AddMethod(type, Selector("touchesEndedWithEvent:"), (nint)(delegate* unmanaged<nint, nint, nint, void>)&Up, "v@:@") == 0 ||
            AddMethod(type, Selector("touchesCancelledWithEvent:"), (nint)(delegate* unmanaged<nint, nint, nint, void>)&Cancel,
                "v@:@") == 0)
        {
            DisposeClass(type);
            return false;
        }
        RegisterClass(type);
        _type = type;
        return true;
    }

    [UnmanagedCallersOnly]
    private static void Down(nint self, nint command, nint nativeEvent) => Dispatch(self, nativeEvent, TouchInputKind.Down, 1);

    [UnmanagedCallersOnly]
    private static void Move(nint self, nint command, nint nativeEvent) => Dispatch(self, nativeEvent, TouchInputKind.Move, 2);

    [UnmanagedCallersOnly]
    private static void Up(nint self, nint command, nint nativeEvent) => Dispatch(self, nativeEvent, TouchInputKind.Up, 8);

    [UnmanagedCallersOnly]
    private static void Cancel(nint self, nint command, nint nativeEvent) => Dispatch(self, nativeEvent, TouchInputKind.Cancel, 16);

    private static void Dispatch(nint self, nint nativeEvent, TouchInputKind kind, nuint phase)
    {
        if (MacPlatform.Current is not { } platform) { return; }
        nint window = Get(Get(self, Selector("view")), Selector("window"));
        int count = platform.DispatchSurfaceCallback(window, (nativeEvent, kind, phase),
            static (surface, args) => surface.ReadDirectTouches(args.nativeEvent, args.kind, args.phase), -1);
        nint state = Get(self, Selector("state"));
        if (count > 0 && kind == TouchInputKind.Down && state == 0) { Send(self, Selector("setState:"), (nint)1); }
        else if (count == 0 && state is 1 or 2 && kind is TouchInputKind.Up or TouchInputKind.Cancel)
        {
            Send(self, Selector("setState:"), kind == TouchInputKind.Up ? (nint)3 : 4);
        }
    }
}
