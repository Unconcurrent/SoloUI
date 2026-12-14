using System.Runtime.Versioning;

namespace SoloUI.Terminal.Platform.Windows;

[SupportedOSPlatform("windows")]
internal sealed class WindowsUpdateLaunchBoundary(string readyPrefix = WindowsUpdateLaunchBoundary.ReadyPrefix) : IDisposable
{
    internal const string Admission = @"Global\SoloTerm.Update.LaunchAdmission";
    internal const string ReadyPrefix = @"Global\SoloTerm.Update.LaunchReady.";
    private static readonly List<EventWaitHandle> _retiringUntilExit = [];
    private EventWaitHandle? _ready;
    private bool _prepared;
    private bool _transferred;

    internal Task PrepareAsync() => Task.Run(() =>
    {
        if (_prepared) { return; }
        using var admission = new Mutex(false, Admission);
        try
        {
            if (!admission.WaitOne(TimeSpan.FromSeconds(30))) { throw new IOException("The launch boundary is busy."); }
        }
        catch (AbandonedMutexException) { }
        try
        {
            _ready ??= new(false, EventResetMode.ManualReset,
                readyPrefix + Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            _ready.Reset();
            _prepared = true;
        }
        finally { admission.ReleaseMutex(); }
    });

    internal void Transfer() => _transferred = true;

    internal void Cancel()
    {
        if (_transferred) { return; }
        _ready?.Set();
        _prepared = false;
    }

    public void Dispose()
    {
        if (_ready is not { } ready) { return; }
        if (_prepared && !_transferred)
        {
            // Keep the confirmed exit discoverable through final cleanup, until the OS closes its process handles.
            // Production has one updater and one final retirement per process; continuation uses Cancel instead.
            lock (_retiringUntilExit) { _retiringUntilExit.Add(ready); }
        }
        else { ready.Dispose(); }
        _ready = null;
    }
}
