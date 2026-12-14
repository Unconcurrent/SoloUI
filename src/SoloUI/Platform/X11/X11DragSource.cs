using System.Drawing;
using System.Runtime.Versioning;
using System.Text;
using SoloUI.Input;
using SoloUI.Platform.Linux;
using SoloUI.Text;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed unsafe class X11DragSource(X11Platform platform, X11Surface originSurface, X11Origin press,
    uint endpoint, DragEffects allowed, uint mime, DragData? localText, X11ExternalMovePeer peer) : IDisposable
{
    private readonly TaskCompletionSource<Result<DragEffects, PlatformException>> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<uint, int> _statusRequests = [];
    private X11DragDestination _target;
    private X11DragPosition _latest;
    private X11DragPosition? _sent;
    private DragEffects _accepted;
    private int _targetGeneration;
    // Each local leg runs on the same XCB connection. Its client message carries the server's
    // full sequence for that checked SendEvent, so identical wire fields cannot revive an older leg.
    private uint _enterSequence;
    private uint _positionSequence;
    private uint _statusSequence;
    private uint _dropSequence;
    private uint _finishSequence;
    private bool _localDestination;
    private X11DragTarget? _localTarget;
    private LocalTextRotation? _rotation;
    private DragEffects _destinationEffects;
    private bool _externalDestination;
    private bool _externalOffered;
    private int _externalPublications;
    private bool _released;
    private bool _dropped;
    private bool _ownsGrab = true;

    internal uint Endpoint { get; } = endpoint;
    internal X11Surface Surface => originSurface;
    internal long Deadline { get; private set; } = long.MaxValue;
    internal bool Finished { get; private set; }
    private uint Selection => Atoms["XdndSelection"];
    private uint ExternalMoveFormat => Atoms["UTF8_STRING"];
    internal bool Captures(ushort device) => !Finished && !_released && device == press.Device;
    internal ValueTask<Result<DragEffects, PlatformException>> Completion => new(_completion.Task);

    private X11Desktop Desktop => platform.Desktop;
    private X11Atoms Atoms => Desktop.Atoms;

    internal static Result<X11DragSource, PlatformException> Create(X11Platform platform,
        X11Surface surface, DragData data, DragEffects allowed, X11Origin press, X11ExternalMovePeer externalPeer)
    {
        var desktop = platform.Desktop;
        var connection = desktop.Connection;
        uint endpoint = connection.NewId();
        var created = connection.Check(XcbWindowNative.Create(connection.Handle, 0, endpoint, connection.Screen.Root,
            0, 0, 1, 1, 0, 2, 0, 0, null));
        if (!created.IsSuccess) { return new(created.Error); }

        bool transferred = false;
        try
        {
            var payload = LinuxDataPayload.Drag(data);
            uint mime = desktop.Atoms[payload.Files ? "text/uri-list" : "text/plain;charset=utf-8"];
            var formats = new Dictionary<uint, byte[]> { [mime] = payload.Bytes };
            if (!payload.Files)
            {
                formats[desktop.Atoms["UTF8_STRING"]] = payload.Bytes;
                formats[desktop.Atoms["text/plain"]] = payload.Bytes;
            }
            var localText = allowed == DragEffects.Copy && data.TextMove is not null &&
                string.Equals(Encoding.UTF8.GetString(payload.Bytes), data.Text, StringComparison.Ordinal) ? data : null;
            // This proof qualifies only complete direct publications. Large payloads keep ordinary INCR Copy.
            var peer = externalPeer.Receiver != 0 && localText is not null && payload.Bytes.Length <= desktop.Clipboard.DirectTextLimit
                ? externalPeer : default;
            var source = new X11DragSource(platform, surface, press, endpoint, allowed, mime, localText, peer);
            var selection = desktop.Clipboard.Own(desktop.Atoms["XdndSelection"], endpoint, formats, press.Timestamp,
                peer.Receiver == 0 ? null : source.RecordExternalPublication);
            if (!selection.IsSuccess) { return new(new PlatformException("X11 refused drag selection ownership.", selection.Error)); }

            if (!source.PublishActions(allowed)) { return new(new PlatformException("X11 refused drag action publication.")); }

            const uint pointer = (1 << 4) | (1 << 5) | (1 << 6);
            var captured = X11DeviceGrabs.Grab(connection, surface.Window, press.Timestamp, press.Device, ownerEvents: false, pointer);
            if (!captured.IsSuccess) { return new(captured.Error); }
            localText?.TextMove?.Activate();
            transferred = true;
            return new(source);
        }
        finally
        {
            if (!transferred)
            {
                desktop.Clipboard.Forget(desktop.Atoms["XdndSelection"], endpoint);
                _ = XcbWindowNative.Destroy(connection.Handle, endpoint);
            }
        }
    }

    internal void Input(ushort kind, uint button, PointF root, uint time, KeyModifiers modifiers)
    {
        if (Finished || _released || kind != 6 && (kind != 5 || press.Button != button)) { return; }
        if (kind == 5)
        {
            _released = true;
            ReleaseGrab();
            Deadline = AfterSeconds(4);
        }
        var point = new Point(LayoutRounding.RoundPhysical(root.X), LayoutRounding.RoundPhysical(root.Y));
        var hit = X11DragDiscovery.Find(Desktop.Connection, Atoms, Endpoint, point);
        if (hit != _target)
        {
            Leave();
            _target = hit;
            _targetGeneration++;
            _localTarget = null;
            _localDestination = localText is not null && hit.Version == 5 && hit.Window == hit.Receiver &&
                platform.FindSurface(hit.Window) is { Mapped: true };
            // An undrained Position can retire without replying. A new local entry verifies
            // its own Status sequence, so it can discard any earlier request for this window.
            if (_localDestination) { _statusRequests.Remove(hit.Window); }
            _externalDestination = QualifiesExternal(hit);
            _externalOffered |= _externalDestination;
            if (!PublishActions(_externalDestination ? allowed | DragEffects.Move : allowed))
            {
                _target = default;
                Dispose();
                return;
            }
            _rotation = null;
            _statusSequence = 0;
            _accepted = DragEffects.None;
            _sent = null;
            if (_target.Window != 0)
            {
                uint offeredFormat = _externalDestination ? ExternalMoveFormat : mime;
                var entered = Send("XdndEnter", out _enterSequence, (uint)_target.Version << 24, offeredFormat, 0, 0);
                if (!entered.IsSuccess)
                {
                    _target = default;
                    if (!PublishActions(allowed)) { Dispose(); return; }
                }
            }
        }

        DragEffects offered = X11DragProtocol.Available(_target.Version, _destinationEffects);
        bool rotate = _localDestination && (modifiers & (KeyModifiers.Control | KeyModifiers.Shift)) == KeyModifiers.Shift;
        _latest = new(point, time, ChooseEffect(offered, modifiers), rotate);
        SendLatestPosition();
        TryDrop();
    }

    internal void BindLocalTarget(X11DragTarget target, uint sequence)
    {
        if (_localDestination && _localTarget is null && !_dropped && !Finished && sequence == _enterSequence &&
            target.Source == Endpoint && target.Surface.Window == _target.Window)
        {
            _localTarget = target;
        }
    }

    internal LocalTextRotation? OfferRotation(X11DragTarget target, uint sequence)
    {
        if (!IsLocalPosition(target, sequence) || _sent is not { Rotate: true } || localText?.TextMove is not { } source)
        {
            return null;
        }

        LocalTextRotation? ticket = null;
        ticket = new(source, () => CanCommitRotation(target, ticket));
        return ticket;
    }

    internal void LocalStatus(X11DragTarget target, uint position, uint response, LocalTextRotation? rotation)
    {
        if (IsLocalPosition(target, position))
        {
            _statusSequence = response;
            _rotation = rotation;
        }
    }

    private bool IsLocalPosition(X11DragTarget target, uint sequence) =>
        !Finished && !_dropped && ReferenceEquals(target, _localTarget) && sequence == _positionSequence &&
        _statusRequests.TryGetValue(target.Surface.Window, out int generation) && generation == _targetGeneration;

    internal bool IsRotationDrop(X11DragTarget target, uint sequence, uint timestamp, LocalTextRotation rotation) =>
        _dropped && !Finished && ReferenceEquals(target, _localTarget) && ReferenceEquals(_rotation, rotation) &&
        sequence == _dropSequence && timestamp == _latest.Timestamp;

    internal LocalTextRotation? ExpectedRotation(X11DragTarget target) =>
        _dropped && !Finished && ReferenceEquals(target, _localTarget) ? _rotation : null;

    internal bool MatchesRotationPayload(string text) => string.Equals(localText?.Text, text, StringComparison.Ordinal);

    private bool CanCommitRotation(X11DragTarget target, LocalTextRotation? rotation) =>
        _dropped && !Finished && rotation is not null && ReferenceEquals(_rotation, rotation) &&
        ReferenceEquals(_localTarget, target) && platform.Drag.IsPendingRotation(target, rotation) &&
        Desktop.Clipboard.Owns(Selection, Endpoint) && Desktop.Clipboard.VerifyOwner(Selection, Endpoint);

    internal void RotationFinished(X11DragTarget target, LocalTextRotation rotation, uint sequence)
    {
        if (_dropped && !Finished && ReferenceEquals(target, _localTarget) && ReferenceEquals(rotation, _rotation))
        {
            _finishSequence = sequence;
        }
    }

    internal void Status(uint target, bool accept, DragEffects action, uint sequence)
    {
        if (Finished || _dropped || !_statusRequests.TryGetValue(target, out int generation)) { return; }
        // For our own receiver, the server delivers the response with the exact send request sequence.
        if (_localDestination && target == _target.Window && generation == _targetGeneration &&
            (_statusSequence == 0 || sequence != _statusSequence)) { return; }
        _statusRequests.Remove(target);
        if (target != _target.Window) { return; }
        if (generation == _targetGeneration && _sent is { } sent)
        {
            _accepted = X11DragProtocol.AcceptStatus(_target.Version, _destinationEffects, sent.Effect, accept, action);
        }
        SendLatestPosition();
        TryDrop();
    }

    internal void FinishedBy(uint target, bool accepted, DragEffects performed, uint sequence)
    {
        if (!_dropped || Finished || target != _target.Window) { return; }
        bool ownsSelection = Desktop.Clipboard.Owns(Selection, Endpoint);
        var effect = X11DragProtocol.Settle(_target.Version, _accepted, accepted, performed, ownsSelection);
        if (_rotation is not { } rotation)
        {
            if (_externalDestination && effect == DragEffects.Move)
            {
                bool sealedMove = _externalPublications == 1 && PeerWindowExists(peer.Receiver) && PeerWindowExists(peer.Requestor) &&
                    Desktop.Clipboard.VerifyOwner(Selection, Endpoint) &&
                    localText?.TextMove?.TrySealExternalMove() == true;
                Finish(sealedMove ? effect : DragEffects.None, transferSealed: sealedMove);
            }
            else { Finish(effect); }
            return;
        }

        if (_finishSequence == 0 || sequence != _finishSequence) { return; }
        bool confirmed = _target.Version == 5 && effect == DragEffects.Copy && rotation.HasCommittedDrop &&
            Desktop.Clipboard.VerifyOwner(Selection, Endpoint);
        Finish(confirmed ? DragEffects.Copy : DragEffects.None, transferSealed: confirmed && rotation.TrySealTransfer());
    }

    internal bool Pump()
    {
        if (Finished) { return true; }
        if (!Desktop.Clipboard.Owns(Atoms["XdndSelection"], Endpoint) || platform.Time.GetTimestamp() >= Deadline)
        {
            Dispose();
            return true;
        }
        return false;
    }

    private void SendLatestPosition()
    {
        if (_target.Window == 0 || _latest.Effect == DragEffects.None || _statusRequests.ContainsKey(_target.Window) ||
            _sent is { } sent && sent.Point == _latest.Point && sent.Effect == _latest.Effect && sent.Rotate == _latest.Rotate)
        {
            return;
        }
        uint position = ((uint)(ushort)_latest.Point.X << 16) | (ushort)_latest.Point.Y;
        _accepted = DragEffects.None;
        _rotation = null;
        _statusSequence = 0;
        if (Send("XdndPosition", out _positionSequence, 0, position, _latest.Timestamp, platform.Drag.Action(_latest.Effect)).IsSuccess)
        {
            _statusRequests.Add(_target.Window, _targetGeneration);
            _sent = _latest;
        }
        else { _target = default; }
    }

    private bool QualifiesExternal(X11DragDestination destination) =>
        !_externalOffered && peer.Receiver != 0 && destination.Window == peer.Receiver && destination.Receiver == peer.Receiver &&
        destination.Version == 5 && platform.FindSurface(destination.Window) is null &&
        !_statusRequests.ContainsKey(destination.Window) && localText?.TextMove?.CanOfferExternalMove() == true;

    private bool PeerWindowExists(uint window)
    {
        var connection = Desktop.Connection;
        return X11Coordinates.Translate(connection, connection.Screen.Root, window, Point.Empty).IsSuccess;
    }

    private bool PublishActions(DragEffects actions)
    {
        if (actions == _destinationEffects) { return true; }
        uint* list = stackalloc uint[3];
        int count = 0;
        if ((actions & DragEffects.Copy) != 0) { list[count++] = Atoms["XdndActionCopy"]; }
        if ((actions & DragEffects.Move) != 0) { list[count++] = Atoms["XdndActionMove"]; }
        if ((actions & DragEffects.Link) != 0) { list[count++] = Atoms["XdndActionLink"]; }
        var connection = Desktop.Connection;
        if (!connection.Check(XcbSelectionNative.SetProperty(connection.Handle, 0, Endpoint, Atoms["XdndActionList"], 4, 32,
            (uint)count, list)).IsSuccess)
        {
            return false;
        }
        _destinationEffects = actions;
        return true;
    }

    private void RecordExternalPublication(X11TextPublication publication)
    {
        // The request must originate after our checked Drop and carry its exact release time.
        if (_externalDestination && _dropped && !Finished && _accepted == DragEffects.Move &&
            publication.Requestor == peer.Requestor && publication.Target == ExternalMoveFormat &&
            publication.Timestamp == _latest.Timestamp && unchecked((int)(publication.Sequence - _dropSequence)) >= 0)
        {
            _externalPublications = Math.Min(_externalPublications + 1, 2);
        }
    }

    private void TryDrop()
    {
        if (!_released || _dropped || _statusRequests.ContainsKey(_target.Window)) { return; }
        if (_accepted == DragEffects.None || _latest.Effect == DragEffects.None || _target.Window == 0 ||
            !Send("XdndDrop", out _dropSequence, 0, _latest.Timestamp).IsSuccess)
        {
            Dispose();
            return;
        }
        _dropped = true;
        Deadline = AfterSeconds(8);
    }

    private Result<PlatformException> Send(string name, out uint sequence,
        uint second = 0, uint third = 0, uint fourth = 0, uint fifth = 0) =>
        platform.SendClientMessage(_target.Receiver, _target.Window, name, out sequence, Endpoint, second, third, fourth, fifth);

    private void Leave()
    {
        if (_target.Window != 0 && !_dropped) { _ = Send("XdndLeave", out _); }
    }

    private long AfterSeconds(int seconds) =>
        (long)Int128.Min(long.MaxValue, (Int128)platform.Time.GetTimestamp() + ((Int128)platform.Time.TimestampFrequency * seconds));

    private static DragEffects ChooseEffect(DragEffects effects, KeyModifiers modifiers)
    {
        var requested = (modifiers & (KeyModifiers.Control | KeyModifiers.Shift)) switch
        {
            KeyModifiers.Control => DragEffects.Copy,
            KeyModifiers.Shift => DragEffects.Move,
            KeyModifiers.Control | KeyModifiers.Shift => DragEffects.Link,
            _ => DragEffects.None,
        };
        return (requested & effects) != 0 ? requested
            : (effects & DragEffects.Copy) != 0 ? DragEffects.Copy
            : (effects & DragEffects.Move) != 0 ? DragEffects.Move : effects & DragEffects.Link;
    }

    private void ReleaseGrab()
    {
        if (!_ownsGrab) { return; }
        _ownsGrab = false;
        _ = X11DeviceGrabs.Release(Desktop.Connection, press.Device);
        platform.RetireDragPress(press);
    }

    private void Finish(DragEffects effect, bool transferSealed = false)
    {
        if (Finished) { return; }
        Finished = true;
        // The original UI continuation owns the one sealed pair after native cleanup.
        if (!transferSealed) { localText?.TextMove?.Retire(); }
        ReleaseGrab();
        Desktop.Clipboard.Forget(Atoms["XdndSelection"], Endpoint);
        _ = XcbWindowNative.Destroy(Desktop.Connection.Handle, Endpoint);
        _completion.SetResult(new(effect));
    }

    public void Dispose()
    {
        if (Finished) { return; }
        Leave();
        Finish(DragEffects.None);
    }

    private readonly record struct X11DragPosition(Point Point, uint Timestamp, DragEffects Effect, bool Rotate);
}

internal readonly record struct X11ExternalMovePeer(uint Receiver, uint Requestor);
