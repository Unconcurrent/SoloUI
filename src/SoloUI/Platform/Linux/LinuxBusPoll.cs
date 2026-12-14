using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

internal interface ILinuxBusPoll
{
    int DescriptorCount { get; }
    long Deadline { get; }
    void Pump();
    int FillDescriptors(Span<PollDescriptor> descriptors);
    void HandleReady(ReadOnlySpan<PollDescriptor> descriptors);
}

[SupportedOSPlatform("linux")]
internal sealed class LinuxBusPoll : ILinuxBusPoll, IDisposable
{
    private readonly List<DbusClient> _clients = [];
    internal void Add(DbusClient client) => _clients.Add(client);
    internal void Remove(DbusClient client) => _clients.Remove(client);

    public int DescriptorCount
    {
        get
        {
            int count = 0;
            foreach (var client in _clients) { count += client.DescriptorCount; }
            return count;
        }
    }

    public long Deadline
    {
        get
        {
            long deadline = long.MaxValue;
            foreach (var client in _clients) { deadline = Math.Min(deadline, client.Deadline); }
            return deadline;
        }
    }

    public void Dispose()
    {
        var failures = default(CleanupFailures);
        foreach (var client in _clients) { failures.Capture(client, static value => value.Dispose()); }
        _clients.Clear();
        failures.ThrowIfAny();
    }

    public void Pump()
    {
        foreach (var client in _clients) { client.Pump(); }
    }

    public int FillDescriptors(Span<PollDescriptor> descriptors)
    {
        int count = 0;
        foreach (var client in _clients) { count += client.FillDescriptors(descriptors[count..]); }
        return count;
    }

    public void HandleReady(ReadOnlySpan<PollDescriptor> descriptors)
    {
        foreach (var client in _clients)
        {
            int count = client.DescriptorCount;
            client.HandleReady(descriptors[..count]);
            descriptors = descriptors[count..];
        }
    }
}
