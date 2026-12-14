using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class LinuxGlibPoll : IDisposable
{
    private const string _glib = "libglib-2.0.so.0";
    private readonly nint _context = DefaultContext();
    private PollDescriptor[] _descriptors = [];
    private int _priority;
    private int _count;
    private bool _ownsContext;

    internal int Count => _count;

    // Keep the context on the same dispatcher as the WPE objects and their managed callbacks.
    internal bool TryStart() => _ownsContext || (_ownsContext = Acquire(_context) != 0);

    internal int Prepare()
    {
        if (!_ownsContext) { return -1; }

        bool ready = PrepareContext(_context, out _priority) != 0;
        int timeout;
        while (true)
        {
            fixed (PollDescriptor* descriptors = _descriptors)
            {
                _count = Query(_context, _priority, out timeout, descriptors, _descriptors.Length);
            }

            if (_count <= _descriptors.Length) { return ready ? 0 : timeout; }
            Array.Resize(ref _descriptors, _count);
        }
    }

    internal void Fill(Span<PollDescriptor> target) => _descriptors.AsSpan(0, _count).CopyTo(target);

    internal bool DispatchReady(ReadOnlySpan<PollDescriptor> results)
    {
        if (!_ownsContext) { return false; }
        // GPollFD uses the same poll constants and field layout as pollfd on Linux.
        fixed (PollDescriptor* descriptors = results)
        {
            if (Check(_context, _priority, descriptors, results.Length) == 0) { return false; }
        }

        Dispatch(_context);
        return true;
    }

    // The desktop wait has ended. Keep this context on its owner until native shutdown completions have run.
    internal void DrainUntil(Func<bool> completed)
    {
        var time = TimeProvider.System;
        long deadline = time.GetTimestamp() + 3 * time.TimestampFrequency;
        while (!completed())
        {
            int remaining = LinuxPollDeadline.Milliseconds(time, deadline);
            if (remaining == 0) { throw new PlatformException("WPE script callbacks did not retire during desktop shutdown."); }
            int timeout = CombineTimeouts(remaining, Prepare());
            var descriptors = _descriptors.AsSpan(0, _count);
            fixed (PollDescriptor* pointer = descriptors)
            {
                if (LinuxPollNative.Poll(pointer, (nuint)descriptors.Length, timeout) < 0)
                {
                    int error = Marshal.GetLastPInvokeError();
                    if (error == 4) { continue; }
                    throw new PlatformException("The WPE shutdown event wait failed.", new Win32Exception(error));
                }
            }
            _ = DispatchReady(descriptors);
        }
    }

    public void Dispose()
    {
        if (!_ownsContext) { return; }
        _ownsContext = false;
        _count = 0;
        ReleaseContext(_context);
    }

    internal static int CombineTimeouts(int framework, int glib) =>
        framework < 0 ? glib : glib < 0 ? framework : Math.Min(framework, glib);

    [LibraryImport(_glib, EntryPoint = "g_main_context_default")]
    private static partial nint DefaultContext();

    [LibraryImport(_glib, EntryPoint = "g_main_context_acquire")]
    private static partial int Acquire(nint context);

    [LibraryImport(_glib, EntryPoint = "g_main_context_prepare")]
    private static partial int PrepareContext(nint context, out int priority);

    [LibraryImport(_glib, EntryPoint = "g_main_context_query")]
    private static partial int Query(nint context, int priority, out int timeout, PollDescriptor* descriptors, int count);

    [LibraryImport(_glib, EntryPoint = "g_main_context_check")]
    private static partial int Check(nint context, int priority, PollDescriptor* descriptors, int count);

    [LibraryImport(_glib, EntryPoint = "g_main_context_dispatch")]
    private static partial void Dispatch(nint context);

    [LibraryImport(_glib, EntryPoint = "g_main_context_release")]
    private static partial void ReleaseContext(nint context);
}
