using System.Drawing;
using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed unsafe partial class MacPlatform
{
    private static nint _observerClass;
    private static MacPlatform? _observerOwner;
    private nint _observer;
    private int _scrollBarStylePending = 1;
    private int _displayConfigurationPending;

    public bool PreferOverlayScrollBars { get; private set; }

    private void ObservePlatformChanges()
    {
        nint type = ObserverClass();
        if (type != 0)
        {
            _observer = Get(Get(type, Selector("alloc")), Selector("init"));
            if (_observer != 0)
            {
                Volatile.Write(ref _observerOwner, this);
                Observe("NSPreferredScrollerStyleDidChangeNotification", "scrollBarStyleChanged:", 0);
                Observe("NSApplicationDidChangeScreenParametersNotification", "displayConfigurationChanged:", _application);
                ObserveMenuTracking();
            }
        }
        DeliverScrollBarStyle();
    }

    private void Observe(string name, string selector, nint sender)
    {
        using var notification = new MacString(name);
        Send(Get(Class("NSNotificationCenter"), Selector("defaultCenter")), Selector("addObserver:selector:name:object:"),
            _observer, Selector(selector), notification.Handle, sender);
    }

    private static nint ObserverClass()
    {
        if (_observerClass != 0) { return _observerClass; }
        nint type = AllocateClass(Class("NSObject"), "SoloUIPlatformObserver", 0);
        if (type == 0) { return 0; }
        if (AddMethod(type, Selector("scrollBarStyleChanged:"),
                (nint)(delegate* unmanaged<nint, nint, nint, void>)&PlatformChanged, "v@:@") == 0
            || AddMethod(type, Selector("displayConfigurationChanged:"),
                (nint)(delegate* unmanaged<nint, nint, nint, void>)&PlatformChanged, "v@:@") == 0
            || !RegisterApplicationMenuActions(type) || !RegisterMenuTrackingObservers(type))
        {
            DisposeClass(type);
            return 0;
        }
        RegisterClass(type);
        return _observerClass = type;
    }

    [UnmanagedCallersOnly]
    private static void PlatformChanged(nint self, nint selector, nint notification)
    {
        if (Volatile.Read(ref _observerOwner) is not { } owner || owner._observer != self) { return; }
        try
        {
            if (selector == Selector("displayConfigurationChanged:")) { Volatile.Write(ref owner._displayConfigurationPending, 1); }
            else { Volatile.Write(ref owner._scrollBarStylePending, 1); }
            owner.Wake();
        }
        catch (Exception error) { owner._notificationFailures.Enqueue(error); }
    }

    private void DeliverScrollBarStyle()
    {
        if (_observer != 0 && Interlocked.Exchange(ref _scrollBarStylePending, 0) == 0) { return; }
        const nint overlay = 1;
        bool preferred = Get(Class("NSScroller"), Selector("preferredScrollerStyle")) == overlay;
        if (PreferOverlayScrollBars == preferred) { return; }
        PreferOverlayScrollBars = preferred;
        _events?.ScrollBarStyleChanged();
    }

    private void RestoreDisplayPlacement()
    {
        if (Interlocked.Exchange(ref _displayConfigurationPending, 0) == 0) { return; }
        nint screens = Get(Class("NSScreen"), Selector("screens"));
        int count = (int)Get(screens, Selector("count"));
        Span<RectangleF> workAreas = count <= 16 ? stackalloc RectangleF[count] : new RectangleF[count];
        for (int index = 0; index < count; index++)
        {
            nint screen = Get(screens, Selector("objectAtIndex:"), (nuint)index);
            workAreas[index] = MacWindow.ScreenWorkArea(screen);
        }
        foreach (var surface in _surfaces)
        {
            if (surface is MacWindow window) { window.RecoverDisplayPlacement(workAreas); }
        }
    }

    private void StopObservingPlatformChanges()
    {
        if (_observer == 0) { return; }
        Volatile.Write(ref _observerOwner, null);
        Send(Get(Class("NSNotificationCenter"), Selector("defaultCenter")), Selector("removeObserver:"), _observer);
        Send(_observer, Selector("release"));
        _observer = 0;
    }
}
