namespace SoloUI.Platform.Wayland;

internal sealed partial class WaylandToplevel
{
    private DesktopWindowSession? _desktopSession;
    private WaylandWindowSession? _windowSession;
    private bool _initialCommitSent;
    private bool _initialSessionConfigured;
    private bool _startupSessionRestored;
    private WindowState? _startupStateFallback;

    internal void SetDesktopSession(DesktopWindowSession? session)
    {
        if (_disposed || ReferenceEquals(_desktopSession, session)) { return; }
        RetireDesktopSession(remove: true);
        _desktopSession = session;
        if (_initialCommitSent) { BeginDesktopSession(); }
    }

    private void BeginDesktopSession()
    {
        if (_windowSession is null && _desktopSession is { Retain: true } session &&
            _globals.SessionManager is { IsBound: true } manager)
        {
            _windowSession = WaylandWindowSession.Open(Connection, manager, _toplevel, session, !_initialCommitSent);
        }
    }

    private void RetireDesktopSession(bool remove)
    {
        if (_windowSession is not { } session) { return; }
        _windowSession = null;
        session.Retire(remove);
        Connection.HasSessionRetirements = true;
        _ = Connection.Flush();
    }

    internal void RequestStartupState(WindowState state)
    {
        if (!_initialSessionConfigured && _windowSession?.RestoreRequested == true)
        {
            _startupStateFallback = state;
        }
        else
        {
            RequestState(state);
        }
    }

    private void ApplyStartupSession()
    {
        if (_initialSessionConfigured) { return; }
        _initialSessionConfigured = true;
        _startupSessionRestored = _windowSession?.ToplevelRestored == true;
        if (!_startupSessionRestored && _startupStateFallback is { } state && state != _state)
        {
            RequestState(state);
        }
        _startupStateFallback = null;
    }
}
