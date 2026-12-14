using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.Wayland;

// The native display/wake part of the platform wait. The owner emits pending
// configurations and repeats around it and supplies its earliest deadline.
[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandPoll(WaylandConnection connection, LinuxWake wake, TimeProvider time)
{
    private const short _readable = 1;
    private const short _writable = 4;
    private const short _failed = 8 | 16 | 32;
    private const int _interrupted = 4;
    private const int _wouldBlock = 11;
    private PollDescriptor[] _descriptors = new PollDescriptor[2];

    internal ILinuxBusPoll? Bus { get; set; }

    internal LinuxGlibPoll? Glib { get; set; }

    internal LinuxPipeTransfers? Transfers { get; set; }

    internal Result<PlatformException> Wait(long deadline)
    {
        bool delivered = false;
        while (true)
        {
            var bus = Bus;
            bus?.Pump();
            int dispatched = connection.DispatchPending();
            if (dispatched < 0)
            {
                return Failure("The Wayland connection could not dispatch events.", connection.Error);
            }

            delivered |= dispatched > 0;
            if (wake.Error != 0)
            {
                return Failure("The platform wake descriptor failed.", wake.Error);
            }

            var glib = Glib;
            int glibTimeout = glib?.Prepare() ?? -1;
            int glibCount = glib?.Count ?? 0;
            int busCount = bus?.DescriptorCount ?? 0;
            Span<PollDescriptor> descriptors = PrepareDescriptors(bus, busCount, glibCount);
            glib?.Fill(descriptors[^glibCount..]);
            long nextDeadline = ServiceDeadline(deadline, bus);
            int timeout = delivered ? 0 : LinuxGlibPoll.CombineTimeouts(
                LinuxPollDeadline.Milliseconds(time, nextDeadline), glibTimeout);
            var polled = PollDisplay(descriptors, timeout, ref delivered);
            if (!polled.IsSuccess) { return new(polled.Error); }
            if (polled.Value < 0) { continue; }

            // A service callback may enqueue native requests. End the prepared
            // display read first, then pump the independent bus between turns.
            delivered |= DispatchServices(bus, descriptors.Slice(2, busCount));
            if (Transfers is { } transfers)
            {
                delivered |= transfers.HandleReady(descriptors.Slice(2 + busCount, descriptors.Length - 2 - busCount - glibCount));
            }

            if (glib?.DispatchReady(descriptors[^glibCount..]) == true || polled.Value == 0)
            {
                return default;
            }
        }
    }

    private Result<int, PlatformException> PollDisplay(Span<PollDescriptor> descriptors, int timeout, ref bool delivered)
    {
        if (connection.PrepareRead() != 0)
        {
            // Pending native events can arrive between dispatch and prepare.
            return connection.Error == 0 ? new(-1)
                : new(Error("The Wayland connection could not prepare an event read.", connection.Error));
        }

        try
        {
            int flushed = connection.Flush();
            int error = Marshal.GetLastPInvokeError();
            if (flushed < 0 && error != _wouldBlock)
            {
                return new(Error("The Wayland connection could not send requests.", error));
            }

            descriptors[0] = new() { Descriptor = connection.Descriptor, Events = (short)(_readable | (flushed < 0 ? _writable : 0)) };
            descriptors[1] = new() { Descriptor = wake.Descriptor, Events = _readable };
            int ready;
            fixed (PollDescriptor* pointer = descriptors)
            {
                ready = LinuxPollNative.Poll(pointer, (nuint)descriptors.Length, timeout);
            }
            if (ready < 0)
            {
                error = Marshal.GetLastPInvokeError();
                return error == _interrupted ? new(-1) : new(Error("The native event wait failed.", error));
            }
            if ((descriptors[0].ReturnedEvents & _failed) != 0)
            {
                return new(Error("The Wayland connection closed during the event wait.", connection.Error));
            }
            if ((descriptors[1].ReturnedEvents & _failed) != 0)
            {
                return new(new PlatformException("The platform wake descriptor closed during the event wait."));
            }
            if ((descriptors[1].ReturnedEvents & _readable) != 0)
            {
                var drained = wake.Drain();
                if (!drained.IsSuccess) { return new(new PlatformException("The platform wake could not be consumed.", drained.Error)); }
                delivered = true;
            }
            if ((descriptors[0].ReturnedEvents & _readable) != 0 && connection.ReadEvents() < 0)
            {
                return new(Error("The Wayland connection could not read events.", connection.Error));
            }
            return new(ready);
        }
        finally { connection.CancelRead(); }
    }

    private long ServiceDeadline(long deadline, ILinuxBusPoll? bus) =>
        Math.Min(Math.Min(deadline, bus?.Deadline ?? long.MaxValue), Transfers?.Deadline ?? long.MaxValue);

    private Span<PollDescriptor> PrepareDescriptors(ILinuxBusPoll? bus, int busCount, int glibCount)
    {
        Transfers?.RemoveFinished();
        int transferCount = Transfers?.DescriptorCount ?? 0;
        int descriptorCount = 2 + busCount + transferCount + glibCount;
        if (_descriptors.Length < descriptorCount)
        {
            Array.Resize(ref _descriptors, Math.Max(descriptorCount, _descriptors.Length * 2));
        }

        Span<PollDescriptor> descriptors = _descriptors.AsSpan(0, descriptorCount);
        if (bus is not null)
        {
            _ = bus.FillDescriptors(descriptors.Slice(2, busCount));
        }

        Transfers?.FillDescriptors(descriptors.Slice(2 + busCount, transferCount));
        return descriptors;
    }

    private static bool DispatchServices(ILinuxBusPoll? bus, ReadOnlySpan<PollDescriptor> descriptors)
    {
        if (bus is null)
        {
            return false;
        }

        bool delivered = false;
        foreach (PollDescriptor descriptor in descriptors)
        {
            delivered |= descriptor.ReturnedEvents != 0;
        }

        bus.HandleReady(descriptors);
        return delivered;
    }

    private static Result<PlatformException> Failure(string message, int error) => new(Error(message, error));

    private static PlatformException Error(string message, int error) => error == 0
        ? new(message) : new(message, new Win32Exception(error));
}
