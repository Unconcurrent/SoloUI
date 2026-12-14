namespace SoloUI.Drawing;

/// <summary>Restores a canvas clip once, in reverse order of creation, during the paint that created it.</summary>
public readonly struct ClipScope : IDisposable
{
    private readonly Canvas? _canvas;
    private readonly long _generation;
    private readonly long _identity;
    private readonly int _depth;

    internal ClipScope(Canvas canvas, long generation, long identity, int depth)
    {
        _canvas = canvas;
        _generation = generation;
        _identity = identity;
        _depth = depth;
    }

    /// <summary>Restores the previous clip, throwing if this scope is stale, copied or disposed out of order.</summary>
    /// <exception cref="InvalidOperationException">This scope is not the canvas's current open scope.</exception>
    public void Dispose()
    {
        if (_canvas is null)
        {
            throw new InvalidOperationException("The clip scope was not created by a canvas.");
        }

        _canvas.RestoreClip(_generation, _identity, _depth);
    }
}
