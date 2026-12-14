using System.Globalization;
using System.Runtime.InteropServices;
using SoloUI.Input;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed partial class MacPlatform
{
    private MacWindowCycle? _windowCycle;

    internal void WindowCycleChanged(MacWindow window)
    {
        if (_alive == 0 || window.CycleGroup is not { } group) { return; }
        if (_windowCycle is null && window.CanCycle) { _windowCycle = new(this, group); }
        if (_windowCycle is { Group: var active } cycle && active == group) { cycle.Publish(); }
    }

    private bool TryWindowCycle(MacWindow window, nint nativeEvent)
    {
        if (_windowCycle is not { } cycle || !window.CanCycle || window.CycleGroup != cycle.Group || !IsActiveShowing(window) ||
            MacKeys.Modifiers((nuint)Get(nativeEvent, Selector("modifierFlags"))) != KeyModifiers.Meta) { return false; }

        var key = MacKeys.Physical((ushort)Get(nativeEvent, Selector("keyCode")));
        return key is Key.Left or Key.Right &&
            cycle.Switch(window, key == Key.Left ? -1 : 1, Boolean(nativeEvent, Selector("isARepeat")) != 0);
    }

    private void DeliverWindowCycle() => _windowCycle?.Deliver();

    private void RetireWindowCycle()
    {
        var cycle = _windowCycle;
        _windowCycle = null;
        cycle?.Dispose();
    }

    private sealed unsafe partial class MacWindowCycle : IDisposable
    {
        private const string _foundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        private const string _graphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
        private const string _system = "/usr/lib/libSystem.B.dylib";
        private const UnixFileMode _userOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        private const int _activationLifetimeMs = 1000;

        private readonly MacPlatform _platform;
        private readonly string _token = Guid.NewGuid().ToString("N");
        private readonly string? _directory;
        private readonly string? _path;
        private readonly nint _center;
        private int _pendingWindow;
        private int _pendingSource;
        private long _postedAt;

        private readonly record struct Entry(int Process, int Window, string Token, nint Application = 0);

        internal string Group { get; }

        internal MacWindowCycle(MacPlatform platform, string group)
        {
            _platform = platform;
            Group = group;
            _directory = OpenDirectory(group);
            if (_directory is null) { return; }
            _center = DistributedCenter();
            if (_center == 0) { return; }
            _path = Path.Combine(_directory, FormattableString.Invariant($"{Environment.ProcessId}-{_token}.windows"));
            using var name = new MacString(NotificationName(_token));
            AddObserver(_center, Environment.ProcessId, &Receive, name.Handle, 0, 4);
        }

        private static string? OpenDirectory(string group)
        {
            if (!OperatingSystem.IsMacOS()) { return null; }
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (home.Length == 0) { return null; }
            string directory = Path.Combine(home, "Library", "Caches", group, "window-cycle");
            try
            {
                var folder = Directory.CreateDirectory(directory, _userOnly);
                return folder.LinkTarget is null && (File.GetUnixFileMode(directory) & ~_userOnly) == 0 ? directory : null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
        }

        private IEnumerable<MacWindow> LocalWindows() => _platform._surfaces.OfType<MacWindow>()
            .Where(window => window.CanCycle && window.CycleGroup == Group);

        internal void Publish()
        {
            if (_path is null) { return; }
            var windows = LocalWindows().Select(window => window.WindowNumber).Where(number => number > 0).ToArray();
            try
            {
                if (windows.Length == 0) { File.Delete(_path); return; }
                string temporary = _path + ".tmp";
                File.WriteAllLines(temporary, windows.Select(number => number.ToString(CultureInfo.InvariantCulture)));
                File.Move(temporary, _path, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }

        internal bool Switch(MacWindow current, int step, bool repeat)
        {
            var entries = LocalWindows().Select(window => new Entry(Environment.ProcessId, window.WindowNumber, _token))
                .Where(entry => entry.Window > 0).ToList();
            ReadPeers(entries);
            if (entries.Count < 2) { return false; }
            entries.Sort(static (first, second) => first.Window.CompareTo(second.Window));
            int index = entries.FindIndex(entry => entry.Process == Environment.ProcessId && entry.Window == current.WindowNumber);
            if (index < 0) { return false; }
            if (repeat) { return true; }

            var target = entries[(index + step + entries.Count) % entries.Count];
            if (target.Process == Environment.ProcessId) { Activate(target.Window); }
            else { HandOff(target); }
            return true;
        }

        private void ReadPeers(List<Entry> entries)
        {
            if (_directory is null || _center == 0) { return; }
            var liveWindows = ReadLiveWindows();
            try
            {
                foreach (var path in Directory.EnumerateFiles(_directory, "*.windows"))
                {
                    var name = Path.GetFileNameWithoutExtension(path);
                    int separator = name.IndexOf('-', StringComparison.Ordinal);
                    if (separator < 1 ||
                        !int.TryParse(name.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out int pid) ||
                        pid <= 0 || pid == Environment.ProcessId) { continue; }
                    string token = name[(separator + 1)..];
                    if (!Guid.TryParseExact(token, "N", out _)) { continue; }
                    nint application = FindPeerApplication(pid);
                    if (application != 0) { ReadPeerFile(path, new(pid, 0, token, application), liveWindows, entries); }
                    else { ReclaimDeadPeer(path, pid); }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }

        private nint FindPeerApplication(int pid)
        {
            nint type = Class("NSRunningApplication");
            nint peer = Get(type, Selector("runningApplicationWithProcessIdentifier:"), (nint)pid);
            if (peer == 0 || Boolean(peer, Selector("isTerminated")) != 0 || Boolean(peer, Selector("isHidden")) != 0) { return 0; }
            using var group = new MacString(Group);
            nint identifier = Get(peer, Selector("bundleIdentifier"));
            if (Boolean(identifier, Selector("isEqualToString:"), group.Handle) != 0) { return peer; }
            nint own = Get(type, Selector("currentApplication"));
            nint executable = Get(own, Selector("executableURL"));
            return executable != 0 && Boolean(Get(peer, Selector("executableURL")), Selector("isEqual:"), executable) != 0 ? peer : 0;
        }

        private static void ReclaimDeadPeer(string path, int pid)
        {
            const int noSuchProcess = 3;
            if (CheckProcess(pid, 0) == 0 || Marshal.GetLastPInvokeError() != noSuchProcess) { return; }
            try
            {
                File.Delete(path);
                File.Delete(path + ".tmp");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }

        private static void ReadPeerFile(string path, Entry peer, HashSet<(int Process, int Window)> live,
            List<Entry> entries)
        {
            try
            {
                var file = new FileInfo(path);
                if (file.LinkTarget is not null || file.Length > 65536) { return; }
                foreach (string value in File.ReadLines(path))
                {
                    if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int window) &&
                        live.Remove((peer.Process, window)))
                    {
                        entries.Add(peer with { Window = window });
                    }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }

        private static HashSet<(int Process, int Window)> ReadLiveWindows()
        {
            var result = new HashSet<(int, int)>();
            nint list = CopyWindowInfo(0x10, 0);
            if (list == 0) { return result; }
            try
            {
                using var pidKey = new MacString("kCGWindowOwnerPID");
                using var numberKey = new MacString("kCGWindowNumber");
                nint count = Get(list, Selector("count"));
                for (nint index = 0; index < count; index++)
                {
                    nint item = Get(list, Selector("objectAtIndex:"), index);
                    int pid = (int)Get(Get(item, Selector("objectForKey:"), pidKey.Handle), Selector("intValue"));
                    int window = (int)Get(Get(item, Selector("objectForKey:"), numberKey.Handle), Selector("intValue"));
                    if (pid > 0 && window > 0) { result.Add((pid, window)); }
                }
            }
            finally { MacGraphics.Release(list); }
            return result;
        }

        private void HandOff(Entry target)
        {
            if (target.Application == 0 || Boolean(target.Application, Selector("isTerminated")) != 0) { return; }
            if (OperatingSystem.IsMacOSVersionAtLeast(14))
            {
                Send(_platform._application, Selector("yieldActivationToApplication:"), target.Application);
            }

            using var name = new MacString(NotificationName(target.Token));
            var payload = FormattableString.Invariant($"{target.Window}:{Environment.ProcessId}:{Environment.TickCount64}");
            using var request = new MacString(payload);
            PostNotification(_center, name.Handle, request.Handle, 0, 1);
        }

        private static string NotificationName(string token) => "org.sologub.SoloUI.window-cycle." + token;

        [UnmanagedCallersOnly]
        private static void Receive(nint center, nint observer, nint name, nint value, nint userInfo)
        {
            if (Current?._windowCycle is not { } cycle || value == 0 || Get(value, Selector("length")) > 43) { return; }
            try
            {
                var fields = Marshal.PtrToStringUTF8(Get(value, Selector("UTF8String")))?.Split(':');
                if (fields is not [var target, var sender, var timestamp] ||
                    !int.TryParse(target, NumberStyles.None, CultureInfo.InvariantCulture, out int window) ||
                    !int.TryParse(sender, NumberStyles.None, CultureInfo.InvariantCulture, out int source) ||
                    !long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out long posted) ||
                    window <= 0 || source <= 0 || !StillCurrent(posted)) { return; }
                cycle._pendingWindow = window;
                cycle._pendingSource = source;
                cycle._postedAt = posted;
                cycle._platform.Wake();
            }
            catch (Exception error) { cycle._platform._notificationFailures.Enqueue(error); }
        }

        private static bool StillCurrent(long posted)
        {
            long now = Environment.TickCount64;
            return posted <= now && now - posted < _activationLifetimeMs;
        }

        internal void Deliver()
        {
            int window = _pendingWindow;
            if (window == 0) { return; }
            _pendingWindow = 0;
            if (!StillCurrent(_postedAt) || Boolean(_platform._application, Selector("isHidden")) != 0) { return; }
            nint source = FindPeerApplication(_pendingSource);
            if (source == 0 || Boolean(source, Selector("isActive")) == 0) { return; }
            var target = LocalWindows().FirstOrDefault(candidate => candidate.WindowNumber == window);
            if (target?.ActivateForCycle() != true) { return; }
            nint current = Get(Class("NSRunningApplication"), Selector("currentApplication"));
            if (OperatingSystem.IsMacOSVersionAtLeast(14))
            {
                Boolean(current, Selector("activateFromApplication:options:"), source, 0);
            }
            else { Boolean(current, Selector("activateWithOptions:"), (nint)2); }
        }

        private void Activate(int window) =>
            LocalWindows().FirstOrDefault(candidate => candidate.WindowNumber == window)?.ActivateForCycle();

        public void Dispose()
        {
            if (_path is null) { return; }
            using var name = new MacString(NotificationName(_token));
            RemoveObserver(_center, Environment.ProcessId, name.Handle, 0);
            try
            {
                File.Delete(_path);
                File.Delete(_path + ".tmp");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }

        [LibraryImport(_foundation, EntryPoint = "CFNotificationCenterGetDistributedCenter")]
        private static partial nint DistributedCenter();

        [LibraryImport(_foundation, EntryPoint = "CFNotificationCenterAddObserver")]
        private static partial void AddObserver(nint center, nint observer,
            delegate* unmanaged<nint, nint, nint, nint, nint, void> callback, nint name, nint value, int suspension);

        [LibraryImport(_foundation, EntryPoint = "CFNotificationCenterRemoveObserver")]
        private static partial void RemoveObserver(nint center, nint observer, nint name, nint value);

        [LibraryImport(_foundation, EntryPoint = "CFNotificationCenterPostNotificationWithOptions")]
        private static partial void PostNotification(nint center, nint name, nint value, nint userInfo, nuint options);

        [LibraryImport(_graphics, EntryPoint = "CGWindowListCopyWindowInfo")]
        private static partial nint CopyWindowInfo(uint options, uint relativeWindow);

        [LibraryImport(_system, EntryPoint = "kill", SetLastError = true)]
        private static partial int CheckProcess(int pid, int signal);
    }
}
