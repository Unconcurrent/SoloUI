using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SoloUI.Input;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class X11Ime : IDisposable
{
    private readonly X11Platform _platform;
    private readonly nint _client;
    private readonly X11ImeKeyReturns _keys = new();
    private readonly X11ImePendingKeys _waiting = new();
    private GCHandle _callback;
    private X11Surface? _desired;
    private ImeContext? _context;
    private PendingContext? _pending;
    private TextInputDeliverySequence? _draining;
    private ushort _retiring;
    private int _generation;
    private uint _style;
    private bool _disposed;
    private bool _faulted;
    private int _failedGeneration = -1;
    private bool _abandonedHandshake;
    private long _requestDeadline = long.MaxValue;
    private bool _started;

    private X11Ime(X11Platform platform, nint client)
    {
        _platform = platform;
        _client = client;
        _callback = GCHandle.Alloc(this);
    }

    internal long Deadline => _requestDeadline;

    internal bool Available => !_disposed && !_faulted && _style != 0;
    private nint Data => GCHandle.ToIntPtr(_callback);

    internal static X11Ime? TryCreate(X11Platform platform)
    {
        if (RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64)) { return null; }
        X11Ime? provider = null;
        bool transferred = false;
        try
        {
            var connection = platform.Desktop.Connection;
            nint client = X11ImeNative.Create(connection.Handle, connection.ScreenNumber, null);
            if (client == 0) { return null; }
            provider = new(platform, client);
            provider.Start();
            transferred = true;
            return provider;
        }
        catch (DllNotFoundException) { return null; }
        catch (EntryPointNotFoundException) { return null; }
        catch (BadImageFormatException) { return null; }
        finally { if (!transferred) { provider?.Dispose(); } }
    }

    private void Start()
    {
        X11ImeNative.InitializeCompoundText();
        X11ImeNative.RequestUtf8(_client, 1);
        X11ImeNative.RequestCompoundText(_client, 1);
        var callbacks = new X11ImeCallbacks
        {
            Forward = (nint)(delegate* unmanaged[Cdecl]<nint, ushort, X11ImeCoreKey*, nint, void>)&OnForward,
            Commit = (nint)(delegate* unmanaged[Cdecl]<nint, ushort, uint, byte*, uint, nint, nuint, nint, void>)&OnCommit,
            PreeditDraw = (nint)(delegate* unmanaged[Cdecl]<nint, ushort, X11ImeDraw*, nint, void>)&OnPreeditDraw,
            PreeditCaret = (nint)(delegate* unmanaged[Cdecl]<nint, ushort, X11ImeCaret*, nint, void>)&OnPreeditCaret,
            PreeditDone = (nint)(delegate* unmanaged[Cdecl]<nint, ushort, nint, void>)&OnPreeditDone,
            Disconnect = (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&OnDisconnect,
        };
        X11ImeNative.SetCallbacks(_client, &callbacks, Data);
        _ = X11ImeNative.Open(_client, (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&OnOpened, 1, Data);
        _started = true;
    }

    internal bool Filter(nint native)
    {
        if (_disposed || _faulted) { return false; }
        return X11ImeNative.Filter(_client, native) != 0;
    }

    internal void SetTarget(X11Surface? surface)
    {
        var next = surface is { Mapped: true, IsDisposed: false, TextInput.Enabled: true } ? surface : null;
        if (ReferenceEquals(_desired, next)) { return; }
        _desired = next;
        RetireInput(preserveQueuedDelivery: true);
    }

    internal void TextStateChanged(X11Surface surface)
    {
        if (!ReferenceEquals(surface, _desired)) { return; }
        int revision = surface.TextInput.Revision;
        if (_context is { } context && context.Generation == _generation &&
            (context.Delivery.Retired || context.Delivery.Revision != revision) ||
            _pending is { } pending && pending.Attempt.Generation == _generation && pending.Attempt.Revision != revision)
        {
            RetireInput();
        }
    }

    internal void RetireInput(bool preserveQueuedDelivery = false)
    {
        _generation++;
        _abandonedHandshake = false;
        if (!preserveQueuedDelivery) { _context?.Delivery.Retire(); }
        _keys.Retire();
        _waiting.Retire();
    }

    internal void Pump()
    {
        if (_disposed) { return; }
        _abandonedHandshake = false;
        if (_draining is { Retired: true }) { _draining = null; }
        if (_faulted || _platform.Time.GetTimestamp() >= _requestDeadline)
        {
            EndConfiguredInput();
            Dispose();
            return;
        }

        if (_context is { } context)
        {
            if (!Current(context))
            {
                _context = null;
                context.Delivery.Retire();
                RetireContext(context.Id);
            }
            else
            {
                UpdateSpot(context);
                SendWaiting(context);
            }
        }

        if (_retiring == 0 && _context is null && _pending is null && _desired is { } target &&
            _style != 0 && _failedGeneration != _generation && _draining is not { Retired: false })
        {
            StartContext(target);
        }

        if (_failedGeneration == _generation) { FallbackWaiting(); }
    }

    internal bool Forward(X11Surface target, in KeyInput input, nint nativeEvent)
    {
        if (!Available || !ReferenceEquals(_desired, target) || _failedGeneration == _generation || _abandonedHandshake)
        {
            FallbackWaiting();
            return false;
        }
        if ((input.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0 &&
            input.Key is not (Key.LeftControl or Key.RightControl or Key.LeftAlt or Key.RightAlt))
        {
            AbandonUnsentHandshake();
            return false;
        }

        byte* native = (byte*)nativeEvent;
        uint code = *(uint*)(native + 16);
        if (code > byte.MaxValue) { return false; }
        var key = new X11ImeCoreKey
        {
            Kind = input.IsDown ? (byte)2 : (byte)3,
            KeyCode = (byte)code,
            Time = *(uint*)(native + 12),
            Root = *(uint*)(native + 20),
            Window = target.Window,
            Child = *(uint*)(native + 28),
            RootX = Coordinate(*(int*)(native + 36) >> 16),
            RootY = Coordinate(*(int*)(native + 40) >> 16),
            X = Coordinate(*(int*)(native + 44) >> 16),
            Y = Coordinate(*(int*)(native + 48) >> 16),
            State = (ushort)*(uint*)(native + 76),
            SameScreen = 1,
        };

        var delivery = _context is { } active && Current(active) ? active.Delivery : null;
        var arrival = new X11ImePendingKey(key, input, _platform.Desktop.Keyboard.CurrentModifiers,
            _generation, target.TextInput.Revision, delivery);
        if (_context is { } context && Current(context) && !_waiting.HasKeys)
        {
            return Send(context, arrival);
        }
        if (_waiting.Enqueue(arrival)) { return true; }

        // The bounded queue cannot retain more input. Retire this provider
        // and settle the exact arrivals already waiting, in native order.
        _faulted = true;
        FallbackWaiting();
        Fallback(target, arrival);
        return true;
    }

    private bool Send(ImeContext context, in X11ImePendingKey arrival)
    {
        var key = arrival.Native;
        var stamp = _keys.Reserve(key.KeyCode, arrival.Input.IsDown, key.Time, key.Window,
            arrival.Input, context.Delivery.Revision, arrival.Modifiers, context.Delivery);
        key.Sequence = stamp.Sequence;
        if (X11ImeNative.Forward(_client, context.Id, &key) != 0)
        {
            context.HasForwarded = true;
            return true;
        }
        _keys.Forget(stamp);
        return false;
    }

    private void SendWaiting(ImeContext context)
    {
        while (_waiting.TryTake(context.Surface.Window, context.Generation, context.Delivery.Revision, out var arrival, context.Delivery))
        {
            if (Send(context, arrival)) { continue; }
            _faulted = true;
            Fallback(context.Surface, arrival);
            FallbackWaiting();
            return;
        }
    }

    private void FallbackWaiting(Action? end = null)
    {
        if (_desired is not { Mapped: true, IsDisposed: false, TextInput.Enabled: true } target)
        {
            end?.Invoke();
            return;
        }
        if (!_waiting.HasKeys)
        {
            end?.Invoke();
            return;
        }
        var delivery = _context is { } context && CurrentScope(context) ? context.Delivery : null;
        var current = new X11ImeAttempt(target.Window, _generation, target.TextInput.Revision);
        _waiting.SettleUnsent(current, delivery, arrival => ApplyFallback(target, arrival, current.Revision), end);
    }

    private void Fallback(X11Surface target, in X11ImePendingKey arrival)
    {
        if (_waiting.AcceptFallback(arrival))
        {
            ApplyFallback(target, arrival, target.TextInput.Revision);
        }
    }

    private void ApplyFallback(X11Surface target, in X11ImePendingKey arrival, int revision) =>
        _platform.ResumeImeKey(target, arrival.Input, arrival.Native.KeyCode, arrival.Modifiers, revision, fallback: true);

    private void AbandonUnsentHandshake()
    {
        bool forwarded = _context is { HasForwarded: true } active && CurrentScope(active);
        if (!_waiting.CanAbandonHandshake(forwarded)) { return; }

        FallbackWaiting(QueueContextEnd);
        RetireInput(preserveQueuedDelivery: true);
        // Further events in this native drain follow the ordinary receiver.
        // The next turn may negotiate a fresh attempt after retiring the old reply.
        _abandonedHandshake = true;
    }

    private void QueueContextEnd()
    {
        if (_context is not { Delivery.Retired: false } context) { return; }
        if (CurrentScope(context) && context.Composition.Length != 0)
        {
            Publish(context, null, string.Empty, 0);
        }
        _draining = context.Delivery;
        context.Surface.Events.EndTextDelivery(context.Delivery);
    }

    private void EndConfiguredInput()
    {
        FallbackWaiting(QueueContextEnd);
        RetireInput(preserveQueuedDelivery: true);
        _style = 0;
        _context = null;
        _pending = null;
        _retiring = 0;
        CompleteRequest();
    }

    private void ArmRequest() =>
        _requestDeadline = _platform.Time.GetTimestamp() + _platform.Time.TimestampFrequency * 2;

    private void CompleteRequest() => _requestDeadline = long.MaxValue;

    private bool Current(ImeContext context) => !_disposed && !_faulted && CurrentScope(context);

    private bool CurrentScope(ImeContext context) => context.Generation == _generation && ReferenceEquals(context.Surface, _desired) &&
        context.Surface is { Mapped: true, IsDisposed: false, TextInput.Enabled: true } &&
        !context.Delivery.Retired && context.Surface.TextInput.Revision == context.Delivery.Revision;

    private static short Coordinate(int position) => (short)Math.Clamp(position, short.MinValue, short.MaxValue);

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _style = 0;
        _keys.Retire();
        _waiting.Retire();
        _context?.Delivery.Retire();
        _draining = null;
        _context = null;
        _pending = null;
        CompleteRequest();
        try { if (_started) { X11ImeNative.Close(_client); } }
        finally
        {
            try { X11ImeNative.Destroy(_client); }
            catch (EntryPointNotFoundException) when (!_started) { }
            finally { if (_callback.IsAllocated) { _callback.Free(); } }
        }
    }

    private sealed class ImeContext(ushort id, X11Surface surface, int generation, TextInputDeliverySequence delivery)
    {
        internal ushort Id { get; } = id;
        internal X11Surface Surface { get; } = surface;
        internal int Generation { get; } = generation;
        internal TextInputDeliverySequence Delivery { get; } = delivery;
        internal bool HasForwarded { get; set; }
        internal X11ImeSpot? Spot { get; set; }
        internal string Composition { get; set; } = string.Empty;
        internal int Cursor { get; set; }
    }

    private sealed record PendingContext(X11Surface Surface, X11ImeAttempt Attempt);
}
