using System.Runtime.Versioning;
using System.Text;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed partial class LinuxStatusItem : IPlatformStatusItem
{
    private const string _path = "/StatusNotifierItem";
    private const string _menuPath = "/StatusNotifierItem/Menu";
    private const string _kde = "org.kde.StatusNotifierItem";
    private const string _freedesktop = "org.freedesktop.StatusNotifierItem";
    private const string _menuInterface = "com.canonical.dbusmenu";
    private const string _properties = "org.freedesktop.DBus.Properties";

    private readonly DbusClient _bus;
    private readonly LinuxBusPoll _poll;
    private readonly Action<long, int> _invoke;
    private StatusItemSnapshot _snapshot;
    private ItemMenu _menu;
    private byte[] _argb;
    private uint _revision = 1;
    private int _nextCommand;
    private bool _disposed;
    private string? _watcher;
    private string? _watcherOwner;
    private string _itemInterface = _kde;

    private LinuxStatusItem(DbusClient bus, LinuxBusPoll poll, StatusItemSnapshot snapshot, Action<long, int> invoke)
    {
        _bus = bus;
        _poll = poll;
        _invoke = invoke;
        _snapshot = snapshot;
        _menu = BuildMenu(snapshot);
        _argb = Render(snapshot);
    }

    internal static async ValueTask<Result<IPlatformStatusItem, PlatformException>> CreateAsync(
        TimeProvider time, LinuxBusPoll poll, StatusItemSnapshot snapshot, Action<long, int> invoke)
    {
        var opened = DbusClient.CreateSession(time);
        if (!opened.IsSuccess) { return new(opened.Error); }
        using var lease = new Opening(opened.Value, poll);
        var item = new LinuxStatusItem(opened.Value, poll, snapshot, invoke);
        opened.Value.MethodCall = item.MethodCall;
        opened.Value.Signal = item.WatcherSignal;
        poll.Add(opened.Value);
        if (!await item.RegisterAsync("org.kde.StatusNotifierWatcher", _path)
            && !await item.RegisterAsync("org.freedesktop.StatusNotifierWatcher", opened.Value.UniqueName))
        {
            return new(new PlatformException("The Linux desktop has no accepting status item watcher."));
        }
        lease.Transferred = true;
        return new(item);
    }

    private async ValueTask<bool> RegisterAsync(string watcher, string registration)
    {
        _watcher = watcher;
        using var subscribed = await CallAsync("org.freedesktop.DBus", "org.freedesktop.DBus", "AddMatch",
            (ref DbusWriter writer) => writer.String(
                $"type='signal',sender='org.freedesktop.DBus',member='NameOwnerChanged',arg0='{watcher}'"), "/org/freedesktop/DBus");
        if (subscribed is null) { return false; }
        using var reply = await CallAsync(watcher, _properties, "Get",
            (ref DbusWriter writer) => writer.String(watcher) && writer.String("IsStatusNotifierHostRegistered"));
        if (reply?.Sender is not { } owner) { return false; }
        var reader = reply.Read();
        if (!reader.TryContainer(out var value) || !value.TryBoolean(out bool registered) || !registered) { return false; }
        _watcherOwner = owner;
        using var result = await CallAsync(owner, watcher, "RegisterStatusNotifierItem",
            (ref DbusWriter writer) => writer.String(registration));
        if (result is null || _watcherOwner != owner) { _watcherOwner = null; return false; }
        _itemInterface = watcher.StartsWith("org.kde.", StringComparison.Ordinal) ? _kde : _freedesktop;
        return true;
    }

    private async ValueTask<DbusMessage?> CallAsync(
        string destination, string contract, string member, Write write, string path = "/StatusNotifierWatcher")
    {
        if (_bus.Failure is not null) { return null; }
        var created = DbusMessage.CreateCall(Encode(destination), Encode(path), Encode(contract), Encode(member));
        if (!created.IsSuccess) { return null; }
        using var call = created.Value;
        var writer = call.Append();
        if (!write(ref writer)) { return null; }

        var queued = _bus.Queue(call, TimeSpan.FromSeconds(3));
        if (!queued.IsSuccess) { return null; }
        var result = await queued.Value.Completion;
        return result.IsSuccess ? result.Value : null;
    }

    private static byte[] Encode(string text) => Encoding.UTF8.GetBytes(text + '\0');

    private void WatcherSignal(DbusMessage message)
    {
        if (message.Sender != "org.freedesktop.DBus"
            || !message.IsSignal("org.freedesktop.DBus\0"u8, "NameOwnerChanged\0"u8)) { return; }
        var reader = message.Read();
        if (reader.TryString(out string name) && name == _watcher && reader.TryString(out string previous)
            && previous == _watcherOwner)
        {
            _watcherOwner = null;
        }
    }

    public Result<PlatformException> Update(StatusItemSnapshot snapshot)
    {
        if (_disposed || _bus.Failure is not null || _watcherOwner is null)
        {
            return new(new PlatformException("The Linux status item connection has ended."));
        }
        byte[] image = Render(snapshot);
        var menu = BuildMenu(snapshot);
        uint revision = unchecked(_revision + 1);
        if (!Signal(_path, _itemInterface, "NewIcon") || !Signal(_path, _itemInterface, "NewTitle")
            || !Signal(_path, _itemInterface, "NewToolTip")
            || !Signal(_menuPath, _menuInterface, "LayoutUpdated", (ref DbusWriter w) => w.UInt32(revision) && w.Int32(0)))
        {
            return new(new PlatformException("The Linux desktop could not be notified of the status item change."));
        }
        _snapshot = snapshot;
        _argb = image;
        _menu = menu;
        _revision = revision;
        return default;
    }

    private bool Signal(string path, string contract, string member, Write? fill = null)
    {
        using var signal = DbusMessage.CreateSignal(path, contract, member);
        if (signal is null) { return false; }
        var writer = signal.Append();
        return (fill is null || fill(ref writer)) && _bus.Send(signal);
    }

    private ItemMenu BuildMenu(StatusItemSnapshot snapshot)
    {
        var commands = new MenuCommand[snapshot.Menu.Length];
        for (int index = 0; index < commands.Length; index++)
        {
            commands[index] = new(checked(++_nextCommand), snapshot.Menu[index]);
        }
        return new(commands);
    }

    private static byte[] Render(StatusItemSnapshot snapshot)
    {
        using var image = snapshot.Render(32);
        var pixels = image.Pixels;
        var output = new byte[pixels.Length];
        for (int index = 0; index < output.Length; index += 4)
        {
            int alpha = pixels[index + 3];
            output[index] = (byte)alpha;
            if (alpha == 0) { continue; }
            output[index + 1] = Straight(pixels[index + 2], alpha);
            output[index + 2] = Straight(pixels[index + 1], alpha);
            output[index + 3] = Straight(pixels[index], alpha);
        }
        return output;
    }

    private static byte Straight(byte value, int alpha) => (byte)((value * 255 + alpha / 2) / alpha);

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _bus.MethodCall = null;
        _bus.Signal = null;
        _poll.Remove(_bus);
        _bus.Dispose();
    }

    private sealed class Opening(DbusClient bus, LinuxBusPoll poll) : IDisposable
    {
        internal bool Transferred { get; set; }
        public void Dispose()
        {
            if (Transferred) { return; }
            poll.Remove(bus);
            bus.Dispose();
        }
    }

    private sealed record ItemMenu(MenuCommand[] Commands);
    private readonly record struct MenuCommand(int NativeId, DesktopStatusCommand Command);
    private delegate bool Write(ref DbusWriter writer);
}
