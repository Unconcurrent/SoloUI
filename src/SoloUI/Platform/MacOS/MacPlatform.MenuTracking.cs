using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

// AppKit tracks every NSMenu in a nested loop: the menu bar, WebKit's context and select menus, a panel's pop-up menus.
// While any of them is open, the shared tracking timer keeps dispatcher work, timers and frames running.
internal sealed unsafe partial class MacPlatform
{
    private int _menuTracking;
    private nint _trackedMenu;
    // The page whose press opened the tracked menu, when a page opened it: WebKit's context and select menus.
    private MacWebViewSession? _trackedMenuPage;

    private void ObserveMenuTracking()
    {
        Observe("NSMenuDidBeginTrackingNotification", "soloUIMenuBeganTracking:", 0);
        Observe("NSMenuDidEndTrackingNotification", "soloUIMenuEndedTracking:", 0);
    }

    private static bool RegisterMenuTrackingObservers(nint target)
    {
        nint tracking = (nint)(delegate* unmanaged<nint, nint, nint, void>)&MenuTrackingChanged;
        return AddMethod(target, Selector("soloUIMenuBeganTracking:"), tracking, "v@:@") != 0 &&
            AddMethod(target, Selector("soloUIMenuEndedTracking:"), tracking, "v@:@") != 0;
    }

    [UnmanagedCallersOnly]
    private static void MenuTrackingChanged(nint self, nint selector, nint notification)
    {
        if (Current is not { } platform || platform._observer != self) { return; }
        platform._callbackFailures.Capture((Platform: platform, Selector: selector, Menu: Get(notification, Selector("object"))),
            static change =>
            {
                var owner = change.Platform;
                // A status menu has its own scope around the blocking popup call.
                if (change.Menu == owner._statusMenuTracking) { return; }
                if (change.Selector == Selector("soloUIMenuBeganTracking:"))
                {
                    Volatile.Write(ref owner._menuTracking, owner._menuTracking + 1);
                    owner._trackedMenu = change.Menu;
                    owner._trackedMenuPage = owner._pressWebView;
                    owner._trackingTimer.Wake();
                    return;
                }
                if (owner._menuTracking == 0) { return; }
                Volatile.Write(ref owner._menuTracking, owner._menuTracking - 1);
                if (owner._menuTracking == 0)
                {
                    owner._trackedMenu = 0;
                    owner._trackedMenuPage = null;
                }
                owner.EndMenuTracking();
            });
    }

    // Wait runs outside every nested AppKit loop, so no menu can still be tracking when it starts.
    private void ResetMenuTracking()
    {
        Volatile.Write(ref _menuTracking, 0);
        _trackedMenu = 0;
        _trackedMenuPage = null;
    }
}
