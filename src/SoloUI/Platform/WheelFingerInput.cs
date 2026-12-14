namespace SoloUI.Platform;

[Flags]
internal enum WheelAxes
{
    None = 0,
    Horizontal = 1,
    Vertical = 2,
}

// The provider invalidates queued gesture metadata without dropping the actual direct scroll delta.
internal sealed class WheelFingerSequence
{
    internal uint Revision { get; private set; }

    internal void Interrupt() => Revision++;
}

internal readonly record struct WheelFingerInput(
    WheelFingerSequence? Sequence, uint Revision, WheelAxes Motion, WheelAxes Stop, long StopTimestamp, long Arrival)
{
    internal bool IsCurrent => Sequence is { } sequence && sequence.Revision == Revision;
}
