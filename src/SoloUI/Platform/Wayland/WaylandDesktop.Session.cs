namespace SoloUI.Platform.Wayland;

internal sealed partial class WaylandDesktop
{
    private void FinishSessionRetirements()
    {
        if (!Connection.HasSessionRetirements || Connection.Error != 0) { return; }
        using var completion = new WaylandProxy(Connection, new SessionRetirement());
        if (!Connection.TryBindSync(completion)) { return; }

        // Disconnect discards buffered requests and the compositor may handle hangup before reading the socket.
        long deadline = (long)Int128.Min(long.MaxValue, (Int128)Time.GetTimestamp() + Time.TimestampFrequency / 4);
        while (completion.IsBound && Time.GetTimestamp() < deadline)
        {
            if (!_poll.Wait(deadline).IsSuccess) { break; }
        }
    }

    private sealed unsafe class SessionRetirement : IWaylandEvents
    {
        public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments) => proxy.Destroy();
    }
}
