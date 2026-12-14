using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsPlatform : IPlatform
{
    private const string _windowClassName = "SoloUI.Win32.Surface";
    private const nuint _modalTimer = 1;
    private const uint _allInput = 0x04ff;
    private const uint _inputAvailable = 4;

    [ThreadStatic]
    private static WindowsPlatform? _current;

    private readonly nint _instance = Win32.GetModuleHandle(null);
    private readonly Lock _wakeLock = new();
    private readonly Queue<NativeOperation> _operations = new();
    private readonly Dictionary<nint, WindowsSurface> _surfaces = [];
    private IPlatformEvents? _events;
    private CleanupFailures _callbackFailures;
    private nint _previousDpi;
    private nint _wakeWindow;
    private bool _legacyDpi;
    private bool _oleInitialized;
    private bool _classRegistered;
    private bool _wakePosted;
    private bool _modalPass;
    private bool _stopping;
    private bool _appearanceChanged;
    private PlatformException? _displayFailure;
    private int _nativeLoopDepth;
    private NativeOperation? _activeOperation;

    private readonly WindowsServices _services;

    private WindowsPlatform() => _services = new WindowsServices(this);

    public TimeProvider Time => TimeProvider.System;
    public IPlatformServices Services => _services;
    public bool ContextMenuOnRelease => true;
    public bool PopupSupportsTransparency => false;
    public TimeSpan DoubleClickTime => TimeSpan.FromMilliseconds(Win32.GetDoubleClickTime());
    public float DoubleClickDistance => SystemDistance(36, 37);
    public float DragThreshold => SystemDistance(68, 69);
    internal nint ServiceWindow => _wakeWindow;

    private static float SystemDistance(int x, int y) =>
        Math.Max(Win32.GetSystemMetrics(x), Win32.GetSystemMetrics(y)) * 48f / WindowsDpi.SystemDpi();
    public SystemAppearance Appearance { get; private set; }

    internal static Result<IPlatform, PlatformException> Create()
    {
        if (_current is not null)
        {
            return new(new PlatformException("This thread already owns a SoloUI Windows backend."));
        }

        var platform = new WindowsPlatform();
        var transferred = false;
        try
        {
            if (platform.Acquire() is { } failure)
            {
                return new(failure);
            }

            transferred = true;
            return new Result<IPlatform, PlatformException>(platform);
        }
        finally
        {
            if (!transferred)
            {
                platform.Dispose();
            }
        }
    }
    private PlatformException? Acquire()
    {
        if (WindowsDpi.HasThreadContext)
        {
            _legacyDpi = !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 15063);
            _previousDpi = Win32.SetThreadDpiAwarenessContext(_legacyDpi ? Win32.PerMonitor : Win32.PerMonitorV2);
            if (_previousDpi == 0)
            {
                return LastError("SetThreadDpiAwarenessContext");
            }
        }
        var ole = Win32.OleInitialize(0);
        if (ole < 0)
        {
            return new PlatformException($"OleInitialize failed (HRESULT 0x{ole:X8}). Use an STA UI thread.");
        }

        _oleInitialized = true;
        fixed (char* name = _windowClassName)
        {
            var windowClass = new Win32.WindowClass
            {
                Size = (uint)sizeof(Win32.WindowClass),
                Style = Win32.WindowClassStyle,
                Procedure = &WindowProcedure,
                ClassName = name,
                Instance = _instance,
            };

            if (Win32.RegisterClass(ref windowClass) == 0)
            {
                return LastError("RegisterClassExW");
            }
        }

        _classRegistered = true;
        _current = this;
        _wakeWindow = Win32.CreateWindow(0, _windowClassName, "", 0, 0, 0, 0, 0, Win32.MessageWindow, 0, _instance, 0);
        if (_wakeWindow == 0)
        {
            return LastError("CreateWindowExW for the dispatcher");
        }

        if (WatchMouseMessages() is { } failure)
        {
            return failure;
        }

        EnablePointerDeviceReporting();
        Appearance = WindowsAppearance.Read();
        return null;
    }

    public void Start(IPlatformEvents events) => _events = events;

    public void Wait(long deadline)
    {
        ThrowCallbackFailures();
        ReleaseUnclaimedPointerHandoff();
        if (_operations.Count != 0)
        {
            deadline = Time.GetTimestamp();
        }

        uint wake = Win32.MsgWaitForMultipleObjectsEx(0, 0, MillisecondsUntil(deadline), _allInput, _inputAvailable);
        if (wake == uint.MaxValue)
        {
            _events?.ConnectionLost(LastError("MsgWaitForMultipleObjectsEx"));
            return;
        }

        // A continuing producer must leave time for managed posts, timers and frames.
        for (var remaining = 256; remaining > 0 && Win32.PeekMessage(out var message, 0, 0, 0, 1) != 0; remaining--)
        {
            if (message.Id == Win32.QuitMessage)
            {
                _events?.ConnectionLost(new PlatformException("The Windows message loop received WM_QUIT."));
                _stopping = true;
                break;
            }

            Win32.TranslateMessage(in message);
            _ = Win32.DispatchMessage(in message);
            ThrowCallbackFailures();
            if (_stopping)
            {
                break;
            }
        }

        // A queued input gesture must see the pending button transitions before it can issue.
        if (!_stopping && _operations.TryPeek(out var operation) &&
            (!operation.RequiresLivePress || !HasQueuedButtonTransitions))
        {
            _operations.Dequeue();
            RunOperation(operation);
        }

        FlushRetiredWindows();
        PublishSurfaceChanges();
        ThrowCallbackFailures();
    }

    public void Wake()
    {
        lock (_wakeLock)
        {
            if (_wakeWindow != 0 && !_wakePosted)
            {
                _wakePosted = Win32.PostMessage(_wakeWindow, Win32.WakeMessage, 0, 0) != 0;
            }
        }
    }

    internal void Enqueue(NativeOperation operation)
    {
        if (_stopping)
        {
            operation.CancelPending();
            return;
        }

        _operations.Enqueue(operation);
        Wake();
    }

    private void RunOperation(NativeOperation operation)
    {
        if (!operation.CanRun)
        {
            operation.CancelPending();
            return;
        }

        _activeOperation = operation;
        EnterNativeLoop();
        try
        {
            operation.Run();
        }
        finally
        {
            LeaveNativeLoop();
            _activeOperation = null;
            FlushRetiredWindows();
            if (_operations.Count > 0)
            {
                Wake();
            }
        }

        ThrowCallbackFailures();
    }

    internal void EnterNativeLoop()
    {
        _nativeLoopDepth++;
        Wake();
    }

    internal void LeaveNativeLoop()
    {
        if (--_nativeLoopDepth == 0)
        {
            _ = Win32.KillTimer(_wakeWindow, _modalTimer);
        }
    }

    internal bool ReleaseGestureCapture(Action release)
    {
        // ReleaseCapture can synchronously send WM_CAPTURECHANGED. Managed turns resume once native issue can proceed.
        var previousPass = _modalPass;
        _modalPass = true;
        try
        {
            release();
        }
        finally
        {
            _modalPass = previousPass;
        }

        return !_stopping;
    }

    internal void PumpModalPass()
    {
        if (_nativeLoopDepth == 0 || _modalPass || _stopping || _events is not { } events)
        {
            return;
        }

        _modalPass = true;
        try
        {
            PublishSurfaceChanges();
            var deadline = events.RunPassInsideNativeModalLoop();
            if (_activeOperation is { CancellationRequested: true } cancelled) { cancelled.CancelActive(); }
            if (deadline is null)
            {
                StopNativeLoop();
            }
            else if (deadline == long.MaxValue)
            {
                _ = Win32.KillTimer(_wakeWindow, _modalTimer);
            }
            else if (Win32.SetTimer(_wakeWindow, _modalTimer, MillisecondsUntil(deadline.Value), 0) == 0)
            {
                events.ConnectionLost(LastError("SetTimer"));
                StopNativeLoop();
            }
        }
        finally
        {
            _modalPass = false;
        }
    }

    private void ThrowCallbackFailures()
    {
        var failures = _callbackFailures;
        _callbackFailures = default;
        failures.ThrowIfAny();
    }

    private void StopNativeLoop()
    {
        if (_stopping)
        {
            return;
        }

        _stopping = true;
        _activeOperation?.CancelActive();
        foreach (var surface in _surfaces.Values)
        {
            _ = Win32.PostMessage(surface.Handle, 0x001f, 0, 0); // WM_CANCELMODE
        }
    }

    private uint MillisecondsUntil(long deadline)
    {
        if (deadline == long.MaxValue)
        {
            return uint.MaxValue;
        }

        var now = Time.GetTimestamp();
        return deadline <= now ? 0 : (uint)Math.Min(int.MaxValue, Math.Ceiling(Time.GetElapsedTime(now, deadline).TotalMilliseconds));
    }

    internal void ReportDisplayFailure(PlatformException failure)
    {
        _displayFailure ??= failure;
        Wake();
    }

    private void PublishSurfaceChanges()
    {
        if (_displayFailure is { } failure)
        {
            _events?.ConnectionLost(failure);
            return;
        }

        if (_appearanceChanged)
        {
            _appearanceChanged = false;
            var appearance = WindowsAppearance.Read();
            if (appearance != Appearance)
            {
                Appearance = appearance;
                _events?.AppearanceChanged(appearance);
            }
        }

        foreach (var surface in _surfaces.Values)
        {
            surface.PublishChanges();
        }
    }

    private void WakeReceived()
    {
        lock (_wakeLock)
        {
            _wakePosted = false;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WindowProcedure(nint window, uint message, nuint wParam, nint lParam)
    {
        var platform = _current;
        if (platform is null)
        {
            return Win32.DefWindowProc(window, message, wParam, lParam);
        }

        try
        {
            return platform.Dispatch(window, message, wParam, lParam);
        }
        catch (Exception exception)
        {
            platform.RecordCallbackFailure(exception);
            return 0;
        }
    }

    internal void RecordCallbackFailure(Exception exception)
    {
        _callbackFailures.Add(exception);
        StopNativeLoop();
    }

    internal nint CreateStatusWindow() =>
        Win32.CreateWindow(0x08000080, _windowClassName, "", Win32.PopupStyle, 0, 0, 1, 1, 0, 0, _instance, 0);

    private nint Dispatch(nint window, uint message, nuint wParam, nint lParam)
    {
        if (_services.DispatchStatus(window, message, wParam, lParam)) { return 0; }
        if (_legacyDpi && message == 0x0081) // WM_NCCREATE on Windows 10 version 1607
        {
            _ = Win32.EnableNonClientDpiScaling(window);
        }

        if (window == _wakeWindow)
        {
            if (message == Win32.WakeMessage)
            {
                WakeReceived();
                PumpModalPass();
                return 0;
            }

            if (message == Win32.TimerMessage && wParam == _modalTimer)
            {
                PumpModalPass();
                return 0;
            }
        }

        if (message is 0x001a or 0x031a or 0x0320)
        {
            _appearanceChanged = true;
            Wake();
        }
        var registered = _surfaces.TryGetValue(window, out var surface);
        if (registered || _windowLoops.ContainsKey(window))
        {
            UpdateNativeWindowLoop(window, message);
        }

        if (surface is not null)
        {
            var result = surface.Dispatch(message, wParam, lParam);
            PumpModalPass();
            return result;
        }

        return Win32.DefWindowProc(window, message, wParam, lParam);
    }

    public void Dispose()
    {
        _stopping = true;
        _services.Dispose();
        while (_operations.TryDequeue(out var operation))
        {
            operation.CancelPending();
        }

        RetireThreadPointerCapture();
        FlushRetiredWindows();
        nint wakeWindow;
        lock (_wakeLock)
        {
            wakeWindow = _wakeWindow;
            _wakeWindow = 0;
        }

        if (wakeWindow != 0)
        {
            _ = Win32.DestroyWindow(wakeWindow);
        }

        if (_classRegistered)
        {
            _ = Win32.UnregisterClass(_windowClassName, _instance);
            _classRegistered = false;
        }

        StopWatchingMouseMessages();
        RestorePointerDeviceReporting();
        if (_current == this)
        {
            _current = null;
        }

        if (_oleInitialized)
        {
            Win32.OleUninitialize();
            _oleInitialized = false;
        }

        if (_previousDpi != 0)
        {
            _ = Win32.SetThreadDpiAwarenessContext(_previousDpi);
            _previousDpi = 0;
        }

        ThrowCallbackFailures();
    }

    internal static PlatformException LastError(string operation) =>
        new($"{operation} failed (Win32 error {Marshal.GetLastPInvokeError()}).");

    internal abstract class NativeOperation
    {
        internal virtual WindowsSurface? Owner => null;
        internal virtual bool CancellationRequested => false;
        internal virtual bool RequiresLivePress => false;
        internal virtual bool CanRun => Owner is null or { Handle: not 0, Visible: true };
        internal abstract void Run();
        internal abstract void CancelPending();
        internal abstract void CancelActive();
    }
}
