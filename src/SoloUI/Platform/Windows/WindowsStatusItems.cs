using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsStatusItems(WindowsPlatform platform) : IDesktopStatusItems, IDisposable
{
    internal const uint CallbackMessage = 0x8051;
    private readonly Dictionary<uint, Item> _items = [];
    private uint _nextId;
    private nint _window;
    private uint _taskbarCreated;

    public ValueTask<Result<IPlatformStatusItem, PlatformException>> CreateAsync(StatusItemSnapshot snapshot, Action<long, int> invoke)
    {
        if (_nextId == ushort.MaxValue || !EnsureWindow())
        {
            return Failure("The Windows status area is unavailable.");
        }
        nint icon = WindowsIcon.CreateSmall(snapshot.Icon);
        if (icon == 0)
        {
            return Failure("Windows could not create the status icon.");
        }
        var item = new Item(this, ++_nextId, snapshot, invoke, icon);
        if (!item.Register())
        {
            item.Dispose();
            return Failure("The Windows shell refused the status item.");
        }
        _items.Add(item.Id, item);
        return new(new Result<IPlatformStatusItem, PlatformException>(item));
    }

    private static ValueTask<Result<IPlatformStatusItem, PlatformException>> Failure(string reason) =>
        new(new Result<IPlatformStatusItem, PlatformException>(new PlatformException(reason)));

    private bool EnsureWindow()
    {
        if (_window != 0) { return true; }
        _taskbarCreated = RegisterMessage("TaskbarCreated");
        _window = platform.CreateStatusWindow();
        return _window != 0;
    }

    internal bool Dispatch(nint window, uint message, nuint wParam, nint lParam)
    {
        if (window == 0 || window != _window) { return false; }
        if (_taskbarCreated != 0 && message == _taskbarCreated)
        {
            EndNotices(notify: true);
            foreach (var item in _items.Values) { _ = item.Register(); }
            return true;
        }
        if (message != CallbackMessage) { return false; }

        uint command = (uint)(nuint)lParam;
        if (_items.TryGetValue(command >> 16, out var current))
        {
            var snapshot = current.Snapshot;
            switch (command & 0xffff)
            {
                case 0x400: // NIN_SELECT
                case 0x401: // NIN_KEYSELECT
                    current.Invoke(snapshot.Version, 0);
                    break;
                case 0x007b: // WM_CONTEXTMENU
                    int x = unchecked((short)(ushort)wParam);
                    int y = unchecked((short)(ushort)(wParam >> 16));
                    platform.Enqueue(new MenuRequest(current, snapshot, x, y));
                    break;
            }
        }
        else { DispatchNotice(command >> 16, command & 0xffff); }
        return true;
    }

    public void Dispose()
    {
        EndNotices(notify: false);
        while (_items.Count > 0) { _items.Values.First().Dispose(); }
        if (_window != 0)
        {
            _ = Win32.DestroyWindow(_window);
            _window = 0;
        }
    }

    private sealed class Item(WindowsStatusItems owner, uint id, StatusItemSnapshot snapshot, Action<long, int> invoke, nint icon)
        : IPlatformStatusItem
    {
        private nint _icon = icon;
        private MenuRequest? _tracking;
        internal uint Id => id;
        internal StatusItemSnapshot Snapshot { get; private set; } = snapshot;
        internal nint Window => owner._window;
        internal bool Alive => _icon != 0;

        internal bool Register()
        {
            var data = Data(Snapshot, _icon);
            if (NotifyIcon(0, ref data) == 0) { return false; }
            data.Version = 4;
            if (NotifyIcon(4, ref data) != 0) { return true; }
            _ = NotifyIcon(2, ref data);
            return false;
        }

        internal void Invoke(long version, int command) => invoke(version, command);

        internal uint ShowMenu(MenuRequest request, nint menu, int x, int y)
        {
            _tracking = request;
            try
            {
                var window = Window;
                _ = Win32.SetForegroundWindow(window);
                uint selected = Win32.TrackPopupMenuEx(menu, 0x0182, x, y, window, 0);
                _ = Win32.PostMessage(window, 0, 0, 0);
                if (selected == 0 && Alive)
                {
                    var data = Data(Snapshot, _icon);
                    _ = NotifyIcon(3, ref data);
                }
                return selected;
            }
            finally { _tracking = null; }
        }

        public Result<PlatformException> Update(StatusItemSnapshot next)
        {
            nint replacement = WindowsIcon.CreateSmall(next.Icon);
            if (replacement == 0) { return new(new PlatformException("Windows could not create the replacement status icon.")); }
            var data = Data(next, replacement);
            if (NotifyIcon(1, ref data) == 0)
            {
                _ = WindowsIcon.Destroy(replacement);
                return new(new PlatformException("The Windows shell refused to update the status item."));
            }
            _ = WindowsIcon.Destroy(_icon);
            _icon = replacement;
            Snapshot = next;
            _tracking?.CancelActive();
            return default;
        }

        private NotifyData Data(StatusItemSnapshot current, nint currentIcon)
        {
            var data = new NotifyData
            {
                Size = (uint)sizeof(NotifyData),
                Window = Window,
                Id = Id,
                Flags = 0x0087, // message, icon, tip, and show tip with version four
                Callback = CallbackMessage,
                Icon = currentIcon,
            };
            int length = Math.Min(current.Title.Length, 127);
            if (length > 0 && char.IsHighSurrogate(current.Title[length - 1])) { length--; }
            current.Title.AsSpan(0, length).CopyTo(new Span<char>(data.Tip, 128));
            return data;
        }

        public void Dispose()
        {
            if (_icon == 0) { return; }
            _tracking?.CancelActive();
            owner._items.Remove(Id);
            var data = Data(Snapshot, _icon);
            _ = NotifyIcon(2, ref data);
            _ = WindowsIcon.Destroy(_icon);
            _icon = 0;
        }
    }

    private sealed class MenuRequest(Item item, StatusItemSnapshot snapshot, int x, int y) : WindowsPlatform.NativeOperation
    {
        internal override bool CanRun => item.Alive && ReferenceEquals(item.Snapshot, snapshot) && snapshot.Menu.Length > 0;
        internal override void Run()
        {
            nint menu = CreatePopupMenu();
            if (menu == 0) { return; }
            try
            {
                for (int index = 0; index < snapshot.Menu.Length; index++)
                {
                    var command = snapshot.Menu[index];
                    if (AppendMenu(menu, command.Enabled ? 0u : 1u, (nuint)index + 1, command.Text) == 0) { return; }
                }
                uint selected = item.ShowMenu(this, menu, x, y);
                if (selected > 0 && selected <= snapshot.Menu.Length && CanRun)
                {
                    item.Invoke(snapshot.Version, snapshot.Menu[selected - 1].Id);
                }
            }
            finally { _ = DestroyMenu(menu); }
        }
        internal override void CancelPending() { }
        internal override void CancelActive() => _ = EndMenu();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyData
    {
        internal uint Size;
        internal nint Window;
        internal uint Id, Flags, Callback;
        internal nint Icon;
        internal fixed char Tip[128];
        internal uint State, StateMask;
        internal fixed char Info[256];
        internal uint Version;
        internal fixed char InfoTitle[64];
        internal uint InfoFlags;
        internal Guid ItemGuid;
        internal nint BalloonIcon;
    }

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    private static partial int NotifyIcon(uint operation, ref NotifyData data);

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterMessage(string name);


    [LibraryImport("user32.dll")]
    private static partial nint CreatePopupMenu();

    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int AppendMenu(nint menu, uint flags, nuint id, string text);

    [LibraryImport("user32.dll")]
    private static partial int DestroyMenu(nint menu);

    [LibraryImport("user32.dll")]
    private static partial int EndMenu();
}
