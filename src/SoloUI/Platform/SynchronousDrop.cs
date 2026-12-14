namespace SoloUI.Platform;

// A native callback can acknowledge only a delivery that has already started. A queued or parked route sees the refusal.
internal sealed class SynchronousDrop
{
    internal bool Started { get; private set; }
    internal bool Refused { get; private set; }

    internal void Start() => Started = true;

    internal void Refuse() => Refused = true;

    internal bool Close()
    {
        Refused = !Started;
        return Started;
    }
}
