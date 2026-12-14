namespace SoloUI;

public sealed partial class Application
{
    private int _descriptionObservers;

    internal bool IsInspectionActive => _descriptionObservers != 0;
    internal DescriptionObservation? DescriptionObserver { get; private set; }
    internal event Action<Control>? DescriptionChanged;

    internal DescriptionPaint? DescribedPaint(Control control) => DescriptionObserver?.Read(control);

    internal IDisposable ObserveDescriptions()
    {
        ChangeInspectionSessions(1);
        return new DescriptionLease(this);
    }

    internal void NotifyDescriptionChanged(Control control) => DescriptionChanged?.Invoke(control);

    internal void ChangeInspectionSessions(int change)
    {
        ThrowIfNotOwningThread();
        int next = checked(_descriptionObservers + change);
        if (next < 0) { throw new InvalidOperationException("A description observer was released twice."); }
        bool starting = _descriptionObservers == 0 && next > 0;
        _descriptionObservers = next;
        if (starting)
        {
            // Only the first observer needs an initial paint to collect text and icon names.
            DescriptionObserver = new(this);
            foreach (var host in _hosts) { host.Root.Root.Invalidate(Affects.Paint); }
        }
        else if (next == 0)
        {
            foreach (var host in _hosts) { host.Frame.RetireDescriptionObservation(); }
            DescriptionObserver = null;
        }
    }

    private sealed class DescriptionLease(Application application) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            application.ThrowIfNotOwningThread();
            if (_disposed) { return; }
            _disposed = true;
            application.ChangeInspectionSessions(-1);
        }
    }
}
