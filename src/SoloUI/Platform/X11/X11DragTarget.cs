using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Input;
using SoloUI.Platform.Linux;
using SoloUI.Text;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed class X11DragTarget : IDisposable
{
    private static long _nextSession;
    private readonly X11Platform _platform;
    private readonly X11Surface _surface;
    private readonly uint _source;
    private readonly uint _target;
    private readonly int _version;
    private readonly bool _hasActionList;
    private readonly DragData _announcement;
    private DragEffects _allowed;
    private DragEffects _suggested;
    private DragEffects _accepted;
    private DragEffects _dropped;
    private LocalTextRotation? _offeredRotation;
    private LocalTextRotation? _acceptedRotation;
    private LocalTextRotation? _droppingRotation;
    private uint _positionSequence;
    private PointF _position;
    private uint _timestamp;
    private X11SelectionRead? _reader;
    private bool _entered;
    private bool _delivered;
    private bool _drop;
    private bool _statusPending;

    internal X11DragTarget(X11Platform platform, X11Surface surface, uint source, int version,
        uint target, DragEffects allowed, bool hasActionList)
    {
        _platform = platform;
        _surface = surface;
        _source = source;
        _target = target;
        _version = version;
        _allowed = X11DragProtocol.Available(version, allowed);
        _hasActionList = hasActionList;
        _announcement = DragData.Announced(target != platform.Desktop.Atoms["text/uri-list"],
            target == platform.Desktop.Atoms["text/uri-list"]);
        long session = Interlocked.Increment(ref _nextSession);
        if (session == 0)
        {
            session = Interlocked.Increment(ref _nextSession);
        }

        Session = new(session);
    }

    internal DragSessionId Session { get; }

    internal X11Surface Surface => _surface;

    internal uint Source => _source;

    internal bool Dropped => _drop;

    internal bool Finished { get; private set; }

    internal long Deadline => _reader?.Deadline ?? long.MaxValue;

    internal void Position(PointF position, uint timestamp, DragEffects action, uint sequence)
    {
        if (_drop || Finished)
        {
            return;
        }

        _position = position;
        _timestamp = timestamp;
        _positionSequence = sequence;
        _offeredRotation = _platform.Drag.FindSource(_source)?.OfferRotation(this, sequence);
        _acceptedRotation = null;
        if (!_hasActionList)
        {
            _allowed = X11DragProtocol.Available(_version, action);
        }

        _suggested = (_allowed & action) == action ? action : DragEffects.None;
        if ((_allowed & _accepted) != _accepted)
        {
            _accepted = DragEffects.None;
        }

        _statusPending = true;
        var kind = _entered ? DragInputKind.Over : DragInputKind.Enter;
        _entered = true;
        Emit(kind, _announcement);
    }

    internal void RefusePosition(uint sequence)
    {
        if (!_drop && !Finished)
        {
            _positionSequence = sequence;
            _offeredRotation = null;
            _statusPending = true;
            Accept(DragEffects.None);
        }
    }

    internal void Accept(DragEffects effect, LocalTextRotation? rotation = null)
    {
        if (!_drop && !Finished)
        {
            _accepted = IsOne(effect) && (_allowed & effect) == effect ? effect : DragEffects.None;
            if (rotation is not null && (!_statusPending || _accepted != DragEffects.Copy || !ReferenceEquals(rotation, _offeredRotation)))
            {
                _accepted = DragEffects.None;
                rotation = null;
            }
            _acceptedRotation = rotation;
            SendStatusIfPending();
        }
    }

    internal void Drop(uint timestamp, uint sequence, bool canDeliver = true)
    {
        if (_drop || Finished)
        {
            return;
        }

        _drop = true;
        _timestamp = timestamp;
        _dropped = !_statusPending && canDeliver ? _accepted : DragEffects.None;
        _statusPending = false;
        var localSource = _platform.Drag.FindSource(_source);
        // A private admission that retired after Status must fail this Drop even if wire Copy is still accepted.
        _droppingRotation = localSource?.ExpectedRotation(this) ?? _acceptedRotation;
        if (_dropped == DragEffects.None || _droppingRotation is { } rotation &&
            (_dropped != DragEffects.Copy || !ReferenceEquals(_acceptedRotation, rotation) ||
                localSource?.IsRotationDrop(this, sequence, timestamp, rotation) != true))
        {
            Fail();
            return;
        }

        var read = X11SelectionRead.Create(_platform.Desktop.Connection, _platform.Desktop.Atoms,
            _platform.Desktop.Atoms["XdndSelection"], [_target], timestamp, _platform.Time, emptyIfUnowned: false, expectedOwner: _source);
        if (!read.IsSuccess)
        {
            Fail();
            return;
        }

        _reader = read.Value;
    }

    internal void NativeEvent(nint nativeEvent) => _reader?.NativeEvent(nativeEvent);

    internal bool Pump()
    {
        if (_reader is not { } reader)
        {
            return false;
        }

        bool changed = reader.Pump(_platform.Time.GetTimestamp());
        if (reader.Outcome is not { } result)
        {
            return changed;
        }

        _reader = null;
        reader.Dispose();
        if (result.IsSuccess)
        {
            if (_droppingRotation is not null &&
                _platform.Drag.FindSource(_source)?.MatchesRotationPayload(result.Value) != true)
            {
                Fail();
                return true;
            }

            var data = LinuxDataPayload.Decode(result.Value, _announcement.HasFiles);
            if (data.IsSuccess)
            {
                _delivered = true;
                Emit(DragInputKind.Drop, data.Value);
                return true;
            }
        }

        Fail();
        return true;
    }

    internal void Complete(bool accept)
    {
        if (_drop && _delivered && !Finished)
        {
            Finish(accept && (_droppingRotation is null or { HasCommittedDrop: true }) ? _dropped : DragEffects.None);
        }
    }

    internal void Retire()
    {
        if (_drop) { Finish(DragEffects.None); }
        else { Leave(); }
    }

    internal void Leave()
    {
        if (!_drop && !Finished)
        {
            EmitLeave();
            Dispose();
        }
    }

    private void Fail()
    {
        EmitLeave();
        Finish(DragEffects.None);
    }

    private void EmitLeave()
    {
        if (_entered) { Emit(DragInputKind.Leave, _announcement); }
    }

    internal void FlushStatus()
    {
        if (_statusPending) { Accept(DragEffects.None); }
    }

    private void SendStatusIfPending()
    {
        if (!_statusPending) { return; }
        _statusPending = false;
        SendStatus();
    }

    private void SendStatus()
    {
        if (_platform.SendClientMessage(_source, _source, "XdndStatus", out uint sequence, _surface.Window,
            _accepted != DragEffects.None ? 3u : 2u, 0, 0, _platform.Drag.Action(_accepted)).IsSuccess)
        {
            _platform.Drag.FindSource(_source)?.LocalStatus(this, _positionSequence, sequence, _acceptedRotation);
        }
    }

    internal bool IsPendingRotation(LocalTextRotation rotation) =>
        _drop && _delivered && !Finished && !_surface.IsDisposed && _surface.Mapped && ReferenceEquals(_droppingRotation, rotation);

    private void Finish(DragEffects effect)
    {
        if (Finished)
        {
            return;
        }

        if (_platform.SendClientMessage(_source, _source, "XdndFinished", out uint sequence, _surface.Window,
            effect != DragEffects.None ? 1u : 0, _platform.Drag.Action(effect)).IsSuccess && _droppingRotation is { } rotation)
        {
            _platform.Drag.FindSource(_source)?.RotationFinished(this, rotation, sequence);
        }
        Dispose();
    }

    private void Emit(DragInputKind kind, DragData data)
    {
        if (!_surface.IsDisposed)
        {
            var input = new DragInput(Session, kind, _position, data, _allowed, _platform.Desktop.Keyboard.Modifiers,
                kind == DragInputKind.Drop ? _dropped : DragEffects.None,
                kind is DragInputKind.Enter or DragInputKind.Over ? _suggested : DragEffects.None,
                LocalTextRotation: kind switch
                {
                    DragInputKind.Enter or DragInputKind.Over => _offeredRotation,
                    DragInputKind.Drop => _droppingRotation,
                    _ => null,
                });
            _surface.Events.Drag(input);
            _platform.RecordEvent();
        }
    }

    private static bool IsOne(DragEffects effect) => effect is DragEffects.Copy or DragEffects.Move or DragEffects.Link;

    public void Dispose()
    {
        if (!Finished)
        {
            Finished = true;
            _reader?.Dispose();
            _reader = null;
        }
    }
}
