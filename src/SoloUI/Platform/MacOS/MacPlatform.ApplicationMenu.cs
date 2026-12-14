using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed unsafe partial class MacPlatform
{
    private (nint Main, nint PreviousMain, nint PreviousServices)? _applicationMenu;
    private nint _statusMenuTracking;
    private nint _aboutPanel;
    private MacWindow? _aboutOwner;
    private MacWindow? _aboutKeyReturn;
    private Action? _checkForUpdates;

    internal void InstallApplicationMenu(string name, string version, string? copyright, string credits, Action? checkForUpdates = null)
    {
        if (_observer == 0 || _applicationMenu is not null) return;
        using var pool = new MacAutoreleasePool();
        nint main = NewMenu(name);
        nint app = NewMenu(name);
        nint services = NewMenu("Services");
        Send(AddMenuItem(main, name), Selector("setSubmenu:"), app);

        nint about = AddMenuItem(app, $"About {name}", "soloUIShowAbout:", target: _observer);
        Send(about, Selector("setRepresentedObject:"), AboutOptions(name, version, copyright, credits));
        _checkForUpdates = checkForUpdates;
        if (checkForUpdates is not null) { AddMenuItem(app, "Check for updates…", "soloUICheckForUpdates:", target: _observer); }
        AddMenuSeparator(app);
        Send(AddMenuItem(app, "Services"), Selector("setSubmenu:"), services);
        AddMenuSeparator(app);
        AddMenuItem(app, $"Hide {name}", "hide:", "h", _application);
        nint hideOthers = AddMenuItem(app, "Hide Others", "hideOtherApplications:", "h", _application);
        const nint optionCommand = (1 << 19) | (1 << 20);
        Send(hideOthers, Selector("setKeyEquivalentModifierMask:"), optionCommand);
        AddMenuItem(app, "Show All", "unhideAllApplications:", target: _application);
        AddMenuSeparator(app);
        AddMenuItem(app, $"Quit {name}", "soloUIQuit:", "q", _observer);

        nint previousMain = Get(Get(_application, Selector("mainMenu")), Selector("retain"));
        nint previousServices = Get(Get(_application, Selector("servicesMenu")), Selector("retain"));
        Send(_application, Selector("setMainMenu:"), main);
        Send(_application, Selector("setServicesMenu:"), services);
        _applicationMenu = (main, previousMain, previousServices);
    }

    private static nint NewMenu(string name)
    {
        using var title = new MacString(name);
        nint menu = Get(Get(Class("NSMenu"), Selector("alloc")), Selector("initWithTitle:"), title.Handle);
        return Get(menu, Selector("autorelease"));
    }

    private static nint AddMenuItem(nint menu, string name, string? action = null, string key = "", nint target = 0)
    {
        using var title = new MacString(name);
        using var shortcut = new MacString(key);
        nint item = Get(menu, Selector("addItemWithTitle:action:keyEquivalent:"), title.Handle,
            action is null ? 0 : Selector(action), shortcut.Handle);
        if (target != 0) { Send(item, Selector("setTarget:"), target); }
        return item;
    }

    private static void AddMenuSeparator(nint menu) =>
        Send(menu, Selector("addItem:"), Get(Class("NSMenuItem"), Selector("separatorItem")));

    private static nint AboutOptions(string name, string version, string? copyright, string credits)
    {
        nint options = Get(Class("NSMutableDictionary"), Selector("dictionary"));
        SetAboutText("ApplicationName", name);
        SetAboutText("ApplicationVersion", $"Version {version}");
        SetAboutText("Version", "");
        if (copyright is not null) SetAboutText("Copyright", copyright);
        using var text = new MacString(credits);
        using var creditsKey = new MacString("Credits");
        nint attributed = Get(Get(Class("NSAttributedString"), Selector("alloc")), Selector("initWithString:"), text.Handle);
        Send(options, Selector("setObject:forKey:"), attributed, creditsKey.Handle);
        Send(attributed, Selector("release"));
        return options;

        void SetAboutText(string key, string value)
        {
            using var option = new MacString(key);
            using var content = new MacString(value);
            Send(options, Selector("setObject:forKey:"), content.Handle, option.Handle);
        }
    }

    private static bool RegisterApplicationMenuActions(nint target)
    {
        nint action = (nint)(delegate* unmanaged<nint, nint, nint, void>)&ApplicationMenuAction;
        return AddMethod(target, Selector("soloUIShowAbout:"), action, "v@:@") != 0 &&
            AddMethod(target, Selector("soloUIQuit:"), action, "v@:@") != 0 &&
            AddMethod(target, Selector("soloUICheckForUpdates:"), action, "v@:@") != 0 &&
            AddMethod(target, Selector("soloUIAboutClosed:"), action, "v@:@") != 0;
    }

    internal void ShowStatusMenu(nint menu, nint button)
    {
        nint previous = _statusMenuTracking;
        Volatile.Write(ref _statusMenuTracking, menu);
        try
        {
            _trackingTimer.Wake();
            _ = PopUpMenu(menu, Selector("popUpMenuPositioningItem:atLocation:inView:"), 0, default, button);
        }
        finally
        {
            Volatile.Write(ref _statusMenuTracking, previous);
            EndMenuTracking();
        }
    }

    private void EndMenuTracking()
    {
        if (!HasNativeTracking) { _trackingTimer.Park(); }
        Wake();
    }

    private void CancelMenuTracking()
    {
        nint menu = _statusMenuTracking != 0 ? _statusMenuTracking : _trackedMenu;
        if (menu != 0) { Send(menu, Selector("cancelTracking")); }
    }

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial byte PopUpMenu(nint receiver, nint selector, nint item, MacPoint location, nint view);

    [UnmanagedCallersOnly]
    private static void ApplicationMenuAction(nint self, nint selector, nint item)
    {
        if (Current is not { } platform || platform._observer != self) return;
        platform._callbackFailures.Capture((Platform: platform, Selector: selector, Item: item), static action =>
        {
            var owner = action.Platform;
            if (action.Selector == Selector("soloUIQuit:")) { _ = owner._events?.TryQuitShortcut(isRepeat: false); }
            else if (action.Selector == Selector("soloUICheckForUpdates:")) { owner._checkForUpdates?.Invoke(); }
            else if (action.Selector == Selector("soloUIAboutClosed:"))
            {
                owner.AboutClosed(Get(action.Item, Selector("object")));
            }
            else
            {
                owner.ShowAbout(Get(action.Item, Selector("representedObject")));
            }
        });
    }

    private void ShowAbout(nint options)
    {
        nint previous = Get(_application, Selector("keyWindow"));
        Send(_application, Selector("orderFrontStandardAboutPanelWithOptions:"), options);
        nint panel = Get(_application, Selector("keyWindow"));
        if (panel == 0 || panel == previous || Find(panel) is not null) return;
        if (_aboutPanel != panel)
        {
            StopObservingAbout();
            _aboutPanel = panel;
            Observe("NSWindowWillCloseNotification", "soloUIAboutClosed:", panel);
        }
        _aboutOwner = Find(previous) as MacWindow;
    }

    private void AboutClosed(nint panel)
    {
        if (_aboutPanel != panel) return;
        nint key = Get(_application, Selector("keyWindow"));
        if (_aboutOwner is { } owner && (key == 0 || key == panel) && Boolean(_application, Selector("isActive")) != 0)
        {
            _aboutKeyReturn = owner;
            Wake();
        }
        StopObservingAbout();
    }

    private void RestoreAboutOwnerKey()
    {
        if (_aboutKeyReturn is not { } owner) return;
        _aboutKeyReturn = null;
        if (Boolean(_application, Selector("isActive")) != 0 && Get(_application, Selector("keyWindow")) == 0 &&
            IsLive(owner) && owner.CanAcceptKeyHandoff)
        {
            Send(owner.NativeWindow, Selector("makeKeyWindow"));
        }
    }

    private void StopObservingAbout()
    {
        if (_aboutPanel == 0) return;
        using var notification = new MacString("NSWindowWillCloseNotification");
        var center = Get(Class("NSNotificationCenter"), Selector("defaultCenter"));
        Send(center, Selector("removeObserver:name:object:"), _observer, notification.Handle, _aboutPanel);
        _aboutPanel = 0;
        _aboutOwner = null;
    }

    private void RetireApplicationMenu()
    {
        if (_applicationMenu is not { } menu) return;
        StopObservingAbout();
        _aboutKeyReturn = null;
        _applicationMenu = null;
        _checkForUpdates = null;
        if (Get(_application, Selector("mainMenu")) == menu.Main)
        {
            Send(_application, Selector("setMainMenu:"), menu.PreviousMain);
            Send(_application, Selector("setServicesMenu:"), menu.PreviousServices);
        }
        Send(menu.PreviousMain, Selector("release"));
        Send(menu.PreviousServices, Selector("release"));
    }
}
