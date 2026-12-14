using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed unsafe class X11Poll(X11Connection connection, LinuxWake wake, TimeProvider time, Action<nint> dispatch)
{
    private const short _readable = 1;
    private const short _failed = 8 | 16 | 32;
    private PollDescriptor[] _descriptors = new PollDescriptor[2];

    internal ILinuxBusPoll? Bus { get; set; }

    internal LinuxGlibPoll? Glib { get; set; }

    internal Func<bool>? PumpNative { get; set; }

    internal Func<long>? NativeDeadline { get; set; }

    internal Result<PlatformException> Wait(long deadline)
    {
        bool delivered = false;
        while (true)
        {
            var bus = Bus;
            bus?.Pump();
            var handled = connection.Dispatch(dispatch, out bool events);
            if (!handled.IsSuccess)
            {
                return handled;
            }

            delivered |= events;
            delivered |= PumpNative?.Invoke() == true;
            if (wake.Error != 0)
            {
                return Failure("The X11 wake descriptor failed.", wake.Error);
            }

            var flushed = connection.Flush();
            if (!flushed.IsSuccess)
            {
                return flushed;
            }

            var glib = Glib;
            int glibTimeout = glib?.Prepare() ?? -1;
            int glibCount = glib?.Count ?? 0;
            int busCount = bus?.DescriptorCount ?? 0;
            Span<PollDescriptor> descriptors = PrepareDescriptors(bus, busCount, glibCount);
            Span<PollDescriptor> busDescriptors = descriptors.Slice(2, busCount);
            glib?.Fill(descriptors[^glibCount..]);
            long until = Math.Min(Math.Min(deadline, bus?.Deadline ?? long.MaxValue), NativeDeadline?.Invoke() ?? long.MaxValue);
            int timeout = delivered ? 0 : LinuxGlibPoll.CombineTimeouts(LinuxPollDeadline.Milliseconds(time, until), glibTimeout);
            var polled = PollDisplay(descriptors, timeout, ref delivered);
            if (!polled.IsSuccess) { return new(polled.Error); }
            if (polled.Value < 0) { continue; }

            delivered |= DispatchBus(bus, busDescriptors);

            if (glib?.DispatchReady(descriptors[^glibCount..]) == true || polled.Value == 0)
            {
                return default;
            }
        }
    }

    private Span<PollDescriptor> PrepareDescriptors(ILinuxBusPoll? bus, int busCount, int glibCount)
    {
        int count = 2 + busCount + glibCount;
        if (_descriptors.Length < count)
        {
            Array.Resize(ref _descriptors, Math.Max(count, _descriptors.Length * 2));
        }

        Span<PollDescriptor> descriptors = _descriptors.AsSpan(0, count);
        descriptors[0] = new() { Descriptor = connection.Descriptor, Events = _readable };
        descriptors[1] = new() { Descriptor = wake.Descriptor, Events = _readable };
        Span<PollDescriptor> busDescriptors = descriptors.Slice(2, busCount);
        bus?.FillDescriptors(busDescriptors);
        return descriptors;
    }

    private static bool DispatchBus(ILinuxBusPoll? bus, ReadOnlySpan<PollDescriptor> descriptors)
    {
        if (bus is null) { return false; }
        bool delivered = false;
        foreach (var descriptor in descriptors) { delivered |= descriptor.ReturnedEvents != 0; }
        bus.HandleReady(descriptors);
        return delivered;
    }

    private Result<int, PlatformException> PollDisplay(Span<PollDescriptor> descriptors, int timeout, ref bool delivered)
    {
        int ready;
        fixed (PollDescriptor* pointer = descriptors)
        {
            ready = LinuxPollNative.Poll(pointer, (nuint)descriptors.Length, timeout);
        }

        if (ready < 0)
        {
            int error = Marshal.GetLastPInvokeError();
            if (error == 4)
            {
                return new(-1);
            }

            return new(new PlatformException("The X11 native event wait failed.", new Win32Exception(error)));
        }

        if ((descriptors[0].ReturnedEvents & _failed) != 0)
        {
            return new(new PlatformException("The X11 connection closed during the native event wait."));
        }

        if ((descriptors[1].ReturnedEvents & _failed) != 0)
        {
            return new(new PlatformException("The X11 wake descriptor closed during the native event wait."));
        }

        if ((descriptors[1].ReturnedEvents & _readable) != 0)
        {
            var drained = wake.Drain();
            if (!drained.IsSuccess)
            {
                return new(new PlatformException("The X11 wake could not be consumed.", drained.Error));
            }

            delivered = true;
        }

        return new(ready);
    }

    private static Result<PlatformException> Failure(string message, int error) =>
        new(new PlatformException(message, new Win32Exception(error)));
}
