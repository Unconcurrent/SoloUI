namespace SoloUI.Controls.Terminal;

/// <summary>Receives input and grid size changes from a terminal control. The caller owns the transport.</summary>
public interface ITerminalTransport
{
    /// <summary>Accepts terminal input or a protocol reply. The supplied bytes can be retained.</summary>
    ValueTask SendAsync(ReadOnlyMemory<byte> bytes);

    /// <summary>Accepts a change to the number of columns and rows in the terminal grid.</summary>
    ValueTask ResizeAsync(int columns, int rows);
}

internal interface IRestoredTerminalFocusTransport
{
    bool UsesConptyFocusProtocol { get; }
    ValueTask SendRestoredFocusAsync(bool focused, ReadOnlyMemory<byte> report);
}
