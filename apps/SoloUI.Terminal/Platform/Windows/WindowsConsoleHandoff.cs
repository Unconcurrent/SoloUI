using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace SoloUI.Terminal.Platform.Windows;

internal sealed unsafe partial class WindowsConsoleHandoff : IDisposable
{
    private static readonly Guid _classId = new("04A53683-3EC1-40DD-932B-DD62BA10EB69");
    private static readonly StrategyBasedComWrappers _wrappers = new();
    private static readonly Guid _proxyClass = new("AD27479D-E0F4-4571-9E52-050C48804ABF");
    private static readonly Guid _proxyFactory = new("D5F569D0-593B-101A-B569-08002B2DBF7A");
    private static readonly Guid _handoffInterface = typeof(IWindowsConsoleHandoff).GUID;

    private readonly object _gate = new();
    private readonly ManualResetEventSlim _ready = new();
    private readonly ManualResetEventSlim _stop = new();
    private readonly Thread _listener;
    private readonly Func<DelegatedConsole, TerminalLaunchReply>? _forward;
    private readonly bool _canPresent;
    private Connection? _connection;
    private ExceptionDispatchInfo? _failure;
    private bool _claimed;

    internal WindowsConsoleHandoff(bool canPresent, Func<DelegatedConsole, TerminalLaunchReply>? forward)
    {
        _canPresent = canPresent;
        _forward = forward;
        _listener = new Thread(Listen) { IsBackground = true, Name = "Console handoff" };
        _listener.Start();
    }

    internal static bool HasInteractiveWindowStation()
    {
        const int userObjectFlags = 1;
        const uint visible = 1;
        if (ProcessIdToSessionId((uint)Environment.ProcessId, out uint session) == 0 || session == 0) { return false; }

        nint station = GetProcessWindowStation();
        return station != 0 && GetUserObjectInformation(station, userObjectFlags, out var flags,
            (uint)sizeof(WindowStationFlags), out _) != 0 && (flags.Flags & visible) != 0;
    }

    internal Connection Receive()
    {
        _ = _ready.Wait(TimeSpan.FromSeconds(15));
        lock (_gate)
        {
            _claimed = true;
            _failure?.Throw();
            var connection = _connection ?? throw new TimeoutException("No delegated console arrived.");
            _connection = null;
            return connection;
        }
    }

    private void Listen()
    {
        try
        {
            Marshal.ThrowExceptionForHR(CoInitializeEx(0, 0));
            nint proxy = 0;
            uint proxyCookie = 0;
            try
            {
                string library = Path.Combine(AppContext.BaseDirectory, "HandoffProxy.dll");
                if (File.Exists(library))
                {
                    proxy = NativeLibrary.Load(library);
                    proxyCookie = RegisterProxy(proxy);
                }
                nint factory = _wrappers.GetOrCreateComInterfaceForObject(new Factory(this), CreateComInterfaceFlags.None);
                try
                {
                    Marshal.ThrowExceptionForHR(CoRegisterClassObject(in _classId, factory, 4, 0, out uint cookie));
                    try { _stop.Wait(); }
                    finally { _ = CoRevokeClassObject(cookie); }
                }
                finally { _ = Marshal.Release(factory); }
            }
            finally
            {
                if (proxyCookie != 0) { _ = CoRevokeClassObject(proxyCookie); }
                CoUninitialize();
                if (proxy != 0) { NativeLibrary.Free(proxy); }
            }
        }
        catch (Exception failure) when (failure is not StackOverflowException)
        {
            TerminalFaults.ReportWorker(failure, "console handoff");
            lock (_gate)
            {
                _failure = ExceptionDispatchInfo.Capture(new IOException("Console handoff failed.", failure));
                _ready.Set();
            }
        }
    }

    private static uint RegisterProxy(nint library)
    {
        var getClass = (delegate* unmanaged[Stdcall]<in Guid, in Guid, out nint, int>)
            NativeLibrary.GetExport(library, "DllGetClassObject");
        Marshal.ThrowExceptionForHR(getClass(in _proxyClass, in _proxyFactory, out nint factory));
        try
        {
            Marshal.ThrowExceptionForHR(CoRegisterClassObject(in _proxyClass, factory, 1, 1, out uint cookie));
            int result = CoRegisterPSClsid(in _handoffInterface, in _proxyClass);
            if (result < 0)
            {
                _ = CoRevokeClassObject(cookie);
                Marshal.ThrowExceptionForHR(result);
            }
            return cookie;
        }
        finally { _ = Marshal.Release(factory); }
    }

    public void Dispose()
    {
        _stop.Set();
        _listener.Join();
        _stop.Dispose();
        _ready.Dispose();
    }

    internal sealed record Connection(WindowsTerminalHost? Host, string? Title, WindowStartupIntent? Startup);

    [GeneratedComClass]
    private sealed partial class Factory(WindowsConsoleHandoff owner) : IConsoleClassFactory
    {
        public int CreateInstance(nint outer, Guid* iid, nint* result)
        {
            if (iid == null || result == null) { return unchecked((int)0x80004003); }
            *result = 0;
            if (outer != 0) { return unchecked((int)0x80040110); }
            nint unknown = _wrappers.GetOrCreateComInterfaceForObject(new Receiver(owner), CreateComInterfaceFlags.None);
            try
            {
                Guid requested = *iid;
                int status = Marshal.QueryInterface(unknown, in requested, out nint pointer);
                *result = pointer;
                return status;
            }
            finally { _ = Marshal.Release(unknown); }
        }

        public int LockServer(int locked) => 0;
    }

    [GeneratedComClass]
    private sealed partial class Receiver(WindowsConsoleHandoff owner) : IWindowsConsoleHandoff
    {
        public int Establish(nint* input, nint* output, nint signal, nint reference, nint server, nint client,
            ConsoleStartupInfo* startup)
        {
            if (input == null || output == null || startup == null) { return unchecked((int)0x80004003); }
            *input = 0;
            *output = 0;
            lock (owner._gate)
            {
                if (owner._claimed) { return unchecked((int)0x800700AA); }
                owner._claimed = true;
                try
                {
                    if (!owner._canPresent)
                    {
                        // OpenConsole passes the refusal to the inbox host before console I/O ownership moves.
                        owner._connection = new(null, null, null);
                        return unchecked((int)0x800705B3); // ERROR_REQUIRES_INTERACTIVE_WINDOWSTATION
                    }
                    string? title = startup->Title == 0 ? null : Marshal.PtrToStringBSTR(startup->Title);
                    var intent = WindowStartupIntent.FromConsole(startup->Flags, startup->Show);
                    var forwarded = owner._forward?.Invoke(new(signal.ToInt64(), reference.ToInt64(),
                        server.ToInt64(), client.ToInt64(), title, intent));
                    if (forwarded is { Admitted: true })
                    {
                        if (forwarded.Error is { } error) { throw new IOException(error); }
                        *input = checked((nint)forwarded.Input);
                        *output = checked((nint)forwarded.Output);
                        owner._connection = new(null, title, intent);
                        return 0;
                    }
                    var host = WindowsTerminalHost.Accept(signal, reference, server, client, out nint read, out nint write);
                    *input = read;
                    *output = write;
                    owner._connection = new(host, title, intent);
                    return 0;
                }
                catch (Exception failure) when (failure is ArgumentException or IOException or InvalidOperationException or
                    System.ComponentModel.Win32Exception or ExternalException)
                {
                    owner._failure = ExceptionDispatchInfo.Capture(new IOException("Console handoff failed.", failure));
                    return Marshal.GetHRForException(failure);
                }
                finally { owner._ready.Set(); }
            }
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint reserved, uint flags);

    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();

    [LibraryImport("ole32.dll")]
    private static partial int CoRegisterClassObject(in Guid clsid, nint factory, uint context, uint flags, out uint cookie);

    [LibraryImport("ole32.dll")]
    private static partial int CoRegisterPSClsid(in Guid iid, in Guid clsid);

    [LibraryImport("ole32.dll")]
    private static partial int CoRevokeClassObject(uint cookie);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowStationFlags { internal int Inherit, Reserved; internal uint Flags; }

    [LibraryImport("kernel32.dll")]
    private static partial int ProcessIdToSessionId(uint processId, out uint sessionId);

    [LibraryImport("user32.dll")]
    private static partial nint GetProcessWindowStation();

    [LibraryImport("user32.dll", EntryPoint = "GetUserObjectInformationW")]
    private static partial int GetUserObjectInformation(nint handle, int index, out WindowStationFlags flags,
        uint length, out uint needed);
}

[GeneratedComInterface]
[Guid("00000001-0000-0000-C000-000000000046")]
internal unsafe partial interface IConsoleClassFactory
{
    [PreserveSig]
    int CreateInstance(nint outer, Guid* iid, nint* result);

    [PreserveSig]
    int LockServer(int locked);
}

[GeneratedComInterface]
[Guid("6F23DA90-15C5-4203-9DB0-64E73F1B1B00")]
internal unsafe partial interface IWindowsConsoleHandoff
{
    [PreserveSig]
    int Establish(nint* input, nint* output, nint signal, nint reference, nint server, nint client, ConsoleStartupInfo* startup);
}

[StructLayout(LayoutKind.Sequential)]
internal struct ConsoleStartupInfo
{
    internal nint Title, IconPath;
    internal int IconIndex;
    internal uint X, Y, Width, Height, Columns, Rows, Fill, Flags;
    internal ushort Show;
}
