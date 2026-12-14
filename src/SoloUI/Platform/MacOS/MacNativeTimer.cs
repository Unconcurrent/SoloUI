using System.Runtime.InteropServices;

namespace SoloUI.Platform.MacOS;

// AppKit can enter a tracking loop while dispatching a mouse event. Its run-loop
// timer keeps framework deadlines and external wakes moving through that loop.
internal sealed unsafe partial class MacNativeTimer : IDisposable
{
    private const double _parkedInterval = 60 * 60 * 24 * 365 * 20d;
    private readonly Lock _lifetime = new();
    private readonly nint _loop;
    private nint _timer;
    private bool _wakePending;

    private MacNativeTimer(nint loop, nint timer)
    {
        _loop = loop;
        _timer = timer;
    }

    internal static Result<MacNativeTimer, PlatformException> Create()
    {
        nint loop = MacRunLoop.Main();
        nint mode = MacRunLoop.CommonModes;
        if (loop == 0 || mode == 0) { return new(new PlatformException("AppKit could not get its common run-loop modes.")); }
        nint timer = Create(0, CurrentAbsoluteTime() + _parkedInterval, _parkedInterval, 0, 0, &OnTimer, 0);
        if (timer == 0) { return new(new PlatformException("Core Foundation refused the AppKit tracking timer.")); }
        bool transferred = false;
        try
        {
            AddTimer(loop, timer, mode);
            var owner = new MacNativeTimer(loop, timer);
            transferred = true;
            return new(owner);
        }
        finally
        {
            if (!transferred) { ReleaseTimer(timer); }
        }
    }

    internal void Schedule(double seconds)
    {
        lock (_lifetime)
        {
            if (_timer != 0 && !_wakePending) { SetNextFireDate(_timer, CurrentAbsoluteTime() + Math.Min(seconds, _parkedInterval)); }
        }
    }

    internal void Wake()
    {
        lock (_lifetime)
        {
            if (_timer == 0 || _wakePending) { return; }
            _wakePending = true;
            SetNextFireDate(_timer, CurrentAbsoluteTime());
            MacRunLoop.Wake(_loop);
        }
    }

    internal void BeginFiring()
    {
        lock (_lifetime) { _wakePending = false; }
    }

    internal void Park()
    {
        lock (_lifetime)
        {
            if (_timer == 0) { return; }
            _wakePending = false;
            SetNextFireDate(_timer, CurrentAbsoluteTime() + _parkedInterval);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnTimer(nint timer, nint context) => MacPlatform.Current?.TrackingTimerFired();

    public void Dispose()
    {
        lock (_lifetime)
        {
            if (_timer == 0) { return; }
            nint timer = _timer;
            _timer = 0;
            ReleaseTimer(timer);
        }
    }

    private static void ReleaseTimer(nint timer)
    {
        try { Invalidate(timer); }
        finally { MacGraphics.Release(timer); }
    }

    [LibraryImport(MacRunLoop.Library, EntryPoint = "CFAbsoluteTimeGetCurrent")]
    private static partial double CurrentAbsoluteTime();

    [LibraryImport(MacRunLoop.Library, EntryPoint = "CFRunLoopTimerCreate")]
    private static partial nint Create(nint allocator, double fire, double interval, nuint flags, nint order,
        delegate* unmanaged<nint, nint, void> callback, nint context);

    [LibraryImport(MacRunLoop.Library, EntryPoint = "CFRunLoopAddTimer")]
    private static partial void AddTimer(nint loop, nint timer, nint mode);

    [LibraryImport(MacRunLoop.Library, EntryPoint = "CFRunLoopTimerSetNextFireDate")]
    private static partial void SetNextFireDate(nint timer, double fire);

    [LibraryImport(MacRunLoop.Library, EntryPoint = "CFRunLoopTimerInvalidate")]
    private static partial void Invalidate(nint timer);

}
