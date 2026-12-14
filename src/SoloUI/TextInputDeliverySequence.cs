namespace SoloUI;

// Only a publication explicitly caused by the edit currently being delivered
// may advance this native sequence. Ordinary refreshes retire its authority.
internal sealed class TextInputDeliverySequence(WindowHost showing, int revision, int lifetime)
{
    private int _revision = revision;
    private int? _ownPublication;
    private bool _applying;

    internal bool Retired { get; private set; }
    internal int Revision => _ownPublication ?? _revision;

    internal bool CanDeliver(WindowHost target) => !Retired && ReferenceEquals(target, showing) &&
        target.Root.Host == showing && target.Root.ReceivesTextInputLifetime(lifetime) &&
        target.Root.ReceivesTextInputRevision(Revision);

    internal bool Begin(WindowHost target)
    {
        if (_applying || !CanDeliver(target)) { Retire(); return false; }
        _applying = true;
        return true;
    }

    internal void Published(int before, int after, TextInputDeliverySequence? cause)
    {
        if (Retired) { return; }
        if (!_applying || !ReferenceEquals(cause, this) || before != Revision) { Retire(); return; }
        _ownPublication = after;
    }

    internal void Finish(bool accepted)
    {
        if (!accepted || !CanDeliver(showing)) { Retire(); return; }
        _revision = Revision;
        _ownPublication = null;
        _applying = false;
    }

    internal void Retire()
    {
        Retired = true;
        _applying = false;
        _ownPublication = null;
    }
}
