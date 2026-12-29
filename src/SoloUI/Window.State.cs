using SoloUI.Platform;

namespace SoloUI;

public partial class Window
{
    private readonly ValueChangeEvent<EventArgs> _stateChanged;
    private WindowState? _requestedState;
    private WindowState _confirmedState;
    internal long DesignStateRequestRevision { get; private set; }

    /// <summary>Gets or initializes whether the first Windows showing requests no activation.</summary>
    public bool ShowWithoutActivation { get; init; }

    /// <summary>Gets the confirmed native state or requests a new state.</summary>
    /// <remarks>A request made before showing is kept until the window is shown.</remarks>
    public WindowState State
    {
        get => _confirmedState;
        set
        {
            VerifyMutable();
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            RequestWindowState(value);
        }
    }

    /// <summary>Occurs when the native backend confirms a new window state.</summary>
    public event UIHandler<EventArgs> StateChanged
    {
        add => _stateChanged.Add(value);
        remove => _stateChanged.Remove(value);
    }

    /// <summary>Handles a confirmed state change before subscribed handlers.</summary>
    /// <param name="args">The event arguments.</param>
    /// <returns>The handler's work.</returns>
    protected virtual ValueTask OnStateChanged(EventArgs args) => default;

    /// <summary>Clears the local startup state request and requests the normal state if shown.</summary>
    public void ResetState()
    {
        VerifyMutable();
        RequestWindowState(null);
    }

    private void RequestWindowState(WindowState? state)
    {
        _requestedState = state;
        DesignStateRequestRevision++;
        Host?.Surface?.RequestState(state ?? WindowState.Normal);
        ActiveDesignSurface?.WindowStateChanged?.Invoke();
    }

    internal bool TryGetRequestedState(out WindowState value)
    {
        value = _requestedState.GetValueOrDefault();
        return _requestedState.HasValue;
    }

    internal void IssueRequestedState(IPlatformWindow surface)
    {
        if (_requestedState is { } state)
        {
            surface.RequestStartupState(state);
        }
    }

    internal void RecordWindowState(WindowState state, bool firstConfiguration)
    {
        bool changed = _confirmedState != state;
        if (changed)
        {
            _confirmedState = state;
            Invalidate(Affects.Measure | Affects.Paint);
            _stateChanged.Raise(EventArgs.Empty);
        }
        if (changed || firstConfiguration) { ActiveDesignSurface?.WindowStateChanged?.Invoke(); }
    }
}
