namespace SoloUI.Terminal.Platform;

internal interface ITerminalHost : IAsyncDisposable
{
    Stream Output { get; }
    // An original client can exit while its transport is still delivering output.
    Task<int> LeaderExit { get; }
    Task<int> Completion { get; }
    int KeyboardFlagCeiling { get; }
    ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellation);
    ValueTask ResizeAsync(int columns, int rows, CancellationToken cancellation);
}
