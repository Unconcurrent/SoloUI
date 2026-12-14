using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed unsafe class MacStatusItems(MacPlatform platform) : IDesktopStatusItems
{
    private static nint _targetClass;

    [ThreadStatic]
    private static Dictionary<nint, Action>? _actions;

    public ValueTask<Result<IPlatformStatusItem, PlatformException>> CreateAsync(StatusItemSnapshot snapshot, Action<long, int> invoke)
    {
        using var scope = new MacAutoreleasePool();
        nint bar = Get(Class("NSStatusBar"), Selector("systemStatusBar"));
        if (bar == 0 || !EnsureTarget())
        {
            return Failure("AppKit has no status area.");
        }
        nint item = Get(bar, Selector("statusItemWithLength:"), -2d);
        if (item == 0) { return Failure("AppKit refused the status item."); }
        var registration = new Item(platform, bar, Get(item, Selector("retain")), invoke);
        var updated = registration.Update(snapshot);
        if (!updated.IsSuccess)
        {
            registration.Dispose();
            return new(new Result<IPlatformStatusItem, PlatformException>(updated.Error));
        }
        return new(new Result<IPlatformStatusItem, PlatformException>(registration));
    }

    private static ValueTask<Result<IPlatformStatusItem, PlatformException>> Failure(string reason) =>
        new(new Result<IPlatformStatusItem, PlatformException>(new PlatformException(reason)));

    private static bool EnsureTarget()
    {
        if (_targetClass != 0) { return true; }
        nint type = AllocateClass(Class("NSObject"), "SoloUIDesktopStatusTarget", 0);
        if (type == 0) { return false; }
        if (AddMethod(type, Selector("soloUIStatusAction:"),
            (nint)(delegate* unmanaged<nint, nint, nint, void>)&Invoke, "v@:@") == 0)
        {
            DisposeClass(type);
            return false;
        }
        RegisterClass(type);
        _targetClass = type;
        return true;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Native callback exception boundary.")]
    [UnmanagedCallersOnly]
    private static void Invoke(nint receiver, nint selector, nint sender)
    {
        try { _actions?.GetValueOrDefault(sender)?.Invoke(); }
        catch (Exception exception) { MacPlatform.Current?.RecordCallbackFailure(exception); }
    }

    private static nint MakeImage(StatusItemSnapshot snapshot)
    {
        using var bitmap = snapshot.Render(32);
        nint data;
        fixed (byte* pixels = bitmap.Pixels)
        {
            data = Get(Class("NSData"), Selector("dataWithBytes:length:"), pixels, (nuint)bitmap.Pixels.Length);
        }
        nint provider = data != 0 ? MacGraphics.CreateDataProvider(data) : 0;
        if (provider == 0) { return 0; }
        nint space = MacGraphics.CreateDeviceRGB();
        nint image = 0;
        try
        {
            if (space == 0) { return 0; }
            image = MacGraphics.CreateImage(32, 32, 8, 32, 128, space, MacGraphics.PremultipliedBgra, provider, null, 0, 0);
            return image == 0 ? 0 : Get(Get(Class("NSImage"), Selector("alloc")), Selector("initWithCGImage:size:"), image,
                new MacSize(16, 16));
        }
        finally
        {
            if (image != 0) { MacGraphics.Release(image); }
            if (space != 0) { MacGraphics.Release(space); }
            MacGraphics.Release(provider);
        }
    }

    private sealed class Item(MacPlatform platform, nint bar, nint registration, Action<long, int> invoke) : IPlatformStatusItem
    {
        private nint _registration = registration;
        private readonly nint _target = Get(Get(_targetClass, Selector("alloc")), Selector("init"));
        private readonly nint _button = Get(registration, Selector("button"));
        private CommandMenu? _menu;
        private nint _shownMenu;
        private StatusItemSnapshot? _snapshot;

        public Result<PlatformException> Update(StatusItemSnapshot snapshot)
        {
            using var scope = new MacAutoreleasePool();
            if (_target == 0 || _button == 0 || _registration == 0)
            {
                return new(new PlatformException("AppKit has no status item button."));
            }
            nint image = MakeImage(snapshot);
            if (image == 0) { return new(new PlatformException("AppKit could not build the status item image.")); }
            try
            {
                var menu = CommandMenu.Create(snapshot, _target, invoke);
                if (!menu.IsSuccess) { return new(menu.Error); }
                var priorMenu = _menu;
                _menu = menu.Value;
                _snapshot = snapshot;
                using var title = new MacString(snapshot.Title);
                Send(_button, Selector("setImage:"), image);
                Send(_button, Selector("setToolTip:"), title.Handle);
                Send(_button, Selector("setTarget:"), _target);
                Send(_button, Selector("setAction:"), Selector("soloUIStatusAction:"));
                _ = Get(_button, Selector("sendActionOn:"), (nuint)((1 << 2) | (1 << 4)));
                (_actions ??= [])[_button] = ButtonAction;
                RetireMenu(priorMenu);
                return default;
            }
            finally { Send(image, Selector("release")); }
        }

        private void ButtonAction()
        {
            if (_snapshot is not { } snapshot) { return; }
            nint app = Get(Class("NSApplication"), Selector("sharedApplication"));
            nint current = Get(app, Selector("currentEvent"));
            if (Get(current, Selector("type")) == 4 && _menu is { Handle: not 0 } menu)
            {
                if (_shownMenu == 0) { ShowMenu(menu.Handle); }
                return;
            }
            invoke(snapshot.Version, 0);
        }

        private void ShowMenu(nint menu)
        {
            nint item = _registration;
            // A dispatcher turn can replace the menu or dispose the item inside the native call.
            _shownMenu = Get(menu, Selector("retain"));
            try { platform.ShowStatusMenu(_shownMenu, _button); }
            finally
            {
                _shownMenu = 0;
                Send(menu, Selector("release"));
                if (_registration == 0) { RemoveRegistration(item); }
            }
        }

        public void Dispose()
        {
            if (_registration == 0) { return; }
            using var scope = new MacAutoreleasePool();
            nint item = _registration;
            _registration = 0;
            _actions?.Remove(_button);
            _snapshot = null;
            var menu = _menu;
            _menu = null;
            RetireMenu(menu);
            if (_shownMenu == 0) { RemoveRegistration(item); }
        }

        private void RetireMenu(CommandMenu? menu)
        {
            if (menu is null) { return; }
            menu.Dispose();
            if (_shownMenu != 0 && _shownMenu == menu.Handle) { Send(_shownMenu, Selector("cancelTracking")); }
        }

        private void RemoveRegistration(nint item)
        {
            Send(bar, Selector("removeStatusItem:"), item);
            // AppKit can still be returning from the button action.
            Send(item, Selector("autorelease"));
            Send(_target, Selector("autorelease"));
        }
    }

    private sealed class CommandMenu(nint handle) : IDisposable
    {
        private readonly List<nint> _senders = [];
        internal nint Handle { get; } = handle;

        internal static Result<CommandMenu, PlatformException> Create(StatusItemSnapshot snapshot, nint target, Action<long, int> invoke)
        {
            if (snapshot.Menu.Length == 0) { return new(new CommandMenu(0)); }
            nint menu = Get(Get(Class("NSMenu"), Selector("alloc")), Selector("init"));
            if (menu == 0) { return new(new PlatformException("AppKit could not allocate the status item menu.")); }
            var result = new CommandMenu(menu);
            Send(menu, Selector("setAutoenablesItems:"), (byte)0);
            using var noShortcut = new MacString(string.Empty);
            foreach (var command in snapshot.Menu)
            {
                using var label = new MacString(command.Text);
                nint item = Get(Get(Class("NSMenuItem"), Selector("alloc")), Selector("initWithTitle:action:keyEquivalent:"),
                    label.Handle, Selector("soloUIStatusAction:"), noShortcut.Handle);
                if (item == 0)
                {
                    result.Dispose();
                    return new(new PlatformException("AppKit could not allocate a status item command."));
                }
                Send(item, Selector("setTarget:"), target);
                Send(item, Selector("setEnabled:"), command.Enabled ? (byte)1 : (byte)0);
                result._senders.Add(item);
                (_actions ??= [])[item] = () => invoke(snapshot.Version, command.Id);
                Send(menu, Selector("addItem:"), item);
                Send(item, Selector("release"));
            }
            return new(result);
        }

        public void Dispose()
        {
            foreach (var sender in _senders) { _actions?.Remove(sender); }
            Send(Handle, Selector("release"));
        }
    }
}
