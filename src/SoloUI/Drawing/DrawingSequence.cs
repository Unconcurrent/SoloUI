namespace SoloUI.Drawing;

/// <summary>An immutable sequence of ordered drawing commands in local coordinates.</summary>
public sealed class DrawingSequence
{
    private readonly DrawingCommand[] _commands;

    /// <summary>Copies the commands in their supplied order for reuse across frames.</summary>
    public DrawingSequence(params DrawingCommand[] commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        _commands = commands.ToArray();
        if (Array.Exists(_commands, static command => command is null))
        {
            throw new ArgumentException("Each drawing command must be supplied.", nameof(commands));
        }
    }

    internal void Replay(Canvas canvas)
    {
        foreach (var command in _commands) { command.Replay(canvas); }
    }
}

public sealed partial class Canvas
{
    /// <summary>Draws the sequence using the current paint origin, clip and rendering context.</summary>
    public void DrawSequence(DrawingSequence sequence)
    {
        EnsurePainting();
        ArgumentNullException.ThrowIfNull(sequence);
        sequence.Replay(this);
    }
}
