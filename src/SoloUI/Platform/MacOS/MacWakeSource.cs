using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed unsafe partial class MacWakeSource : IDisposable
{
    private const string _objectiveC = "/usr/lib/libobjc.A.dylib";
    private static readonly nint _runtime = NativeLibrary.TryLoad(_objectiveC, out nint module) ? module : 0;
    private readonly Lock _lifetime = new();
    private readonly nint _loop;
    private readonly nint _application;
    private readonly nint _event;
    private readonly nint _selector;
    private readonly delegate* unmanaged<nint, nint, nint, byte, void> _post;
    private nint _source;

    private MacWakeSource(nint loop, nint source, nint application, nint wakeEvent, nint selector,
        delegate* unmanaged<nint, nint, nint, byte, void> post)
    {
        _loop = loop;
        _source = source;
        _application = application;
        _event = wakeEvent;
        _selector = selector;
        _post = post;
    }

    internal static Result<MacWakeSource, PlatformException> Create(nint application, nint mode, nint wakeEvent)
    {
        nint loop = MacRunLoop.Main();
        nint selector = Selector("postEvent:atStart:");
        if (wakeEvent == 0 || loop == 0 || selector == 0 || _runtime == 0 ||
            !NativeLibrary.TryGetExport(_runtime, "objc_msgSend", out nint post))
        {
            return new(new PlatformException("AppKit could not bind its dispatcher wake source."));
        }
        var context = new SourceContext { Perform = &OnSignal };
        nint source = Create(0, 0, &context);
        if (source == 0) { return new(new PlatformException("Core Foundation refused the AppKit wake source.")); }
        bool transferred = false;
        nint retainedEvent = 0;
        try
        {
            retainedEvent = Get(wakeEvent, Selector("retain"));
            if (retainedEvent == 0) { return new(new PlatformException("AppKit could not retain the dispatcher wake event.")); }
            // Core Foundation owns the pending signal even when AppKit consumes a marker during modal dispatch.
            AddSource(loop, source, mode);
            var owner = new MacWakeSource(loop, source, application, retainedEvent, selector,
                (delegate* unmanaged<nint, nint, nint, byte, void>)post);
            transferred = true;
            return new(owner);
        }
        finally
        {
            if (!transferred) { ReleaseSource(source, retainedEvent); }
        }
    }

    internal void Signal()
    {
        lock (_lifetime)
        {
            if (_source == 0) { return; }
            SignalSource(_source);
            MacRunLoop.Wake(_loop);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnSignal(nint context) => MacPlatform.Current?.PostWakeEvent();

    // The native callback uses only the event and function bound during acquisition.
    internal void PostEvent() => _post(_application, _selector, _event, 0);

    public void Dispose()
    {
        lock (_lifetime)
        {
            if (_source == 0) { return; }
            nint source = _source;
            _source = 0;
            ReleaseSource(source, _event);
        }
    }

    private static void ReleaseSource(nint source, nint wakeEvent)
    {
        try
        {
            try { Invalidate(source); }
            finally { MacGraphics.Release(source); }
        }
        finally
        {
            if (wakeEvent != 0) { Send(wakeEvent, Selector("release")); }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SourceContext
    {
        public nint Version;
        public nint Info;
        public nint Retain;
        public nint Release;
        public nint CopyDescription;
        public nint Equal;
        public nint Hash;
        public nint Schedule;
        public nint Cancel;
        public delegate* unmanaged<nint, void> Perform;
    }

    [LibraryImport(MacRunLoop.Library, EntryPoint = "CFRunLoopSourceCreate")]
    private static partial nint Create(nint allocator, nint order, SourceContext* context);

    [LibraryImport(MacRunLoop.Library, EntryPoint = "CFRunLoopAddSource")]
    private static partial void AddSource(nint loop, nint source, nint mode);

    [LibraryImport(MacRunLoop.Library, EntryPoint = "CFRunLoopSourceSignal")]
    private static partial void SignalSource(nint source);

    [LibraryImport(MacRunLoop.Library, EntryPoint = "CFRunLoopSourceInvalidate")]
    private static partial void Invalidate(nint source);
}
