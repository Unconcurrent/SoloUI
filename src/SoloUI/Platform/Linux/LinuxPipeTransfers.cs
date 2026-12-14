using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed class LinuxPipeTransfers(TimeProvider time) : IDisposable
{
    private readonly List<LinuxPipeTransfer> _transfers = [];

    internal int DescriptorCount => _transfers.Count;

    internal long Deadline
    {
        get
        {
            long deadline = long.MaxValue;
            foreach (var transfer in _transfers)
            {
                if (!transfer.Finished)
                {
                    deadline = Math.Min(deadline, transfer.Deadline);
                }
            }

            return deadline;
        }
    }

    internal Result<(LinuxPipeTransfer Transfer, int Writer), ClipboardUnavailableException> CreateRead()
    {
        var created = LinuxPipeTransfer.CreateRead(time);
        if (!created.IsSuccess)
        {
            return created;
        }

        bool transferred = false;
        try
        {
            _transfers.Add(created.Value.Transfer);
            transferred = true;
            return created;
        }
        finally
        {
            if (!transferred)
            {
                created.Value.Transfer.Dispose();
                _ = LinuxPollNative.Close(created.Value.Writer);
            }
        }
    }

    internal Result<LinuxPipeTransfer?, ClipboardUnavailableException> Write(int descriptor, byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            _ = LinuxPollNative.Close(descriptor);
            return new((LinuxPipeTransfer?)null);
        }

        var created = LinuxPipeTransfer.CreateWrite(descriptor, time, bytes);
        if (!created.IsSuccess)
        {
            return new(created.Error);
        }

        bool transferred = false;
        try
        {
            _transfers.Add(created.Value);
            transferred = true;
            return new(created.Value);
        }
        finally
        {
            if (!transferred)
            {
                created.Value.Dispose();
            }
        }
    }

    internal void FillDescriptors(Span<PollDescriptor> descriptors)
    {
        for (int index = 0; index < _transfers.Count; index++)
        {
            var transfer = _transfers[index];
            descriptors[index] = new PollDescriptor { Descriptor = transfer.Descriptor, Events = transfer.Events };
        }
    }

    internal bool HandleReady(ReadOnlySpan<PollDescriptor> descriptors)
    {
        bool delivered = false;
        for (int index = 0; index < descriptors.Length; index++)
        {
            var transfer = _transfers[index];
            transfer.Ready(descriptors[index].ReturnedEvents);
            delivered |= transfer.Finished || descriptors[index].ReturnedEvents != 0;
        }

        RemoveFinished();
        return delivered;
    }

    internal void RemoveFinished()
    {
        for (int index = _transfers.Count - 1; index >= 0; index--)
        {
            if (_transfers[index].Finished)
            {
                _transfers[index].Dispose();
                _transfers.RemoveAt(index);
            }
        }

    }

    public void Dispose()
    {
        foreach (var transfer in _transfers)
        {
            transfer.Dispose();
        }

        _transfers.Clear();
    }
}
