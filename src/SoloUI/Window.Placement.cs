using SoloUI.Platform;

namespace SoloUI;

public partial class Window
{
    internal bool TrackDesktopPlacement { get; set; }
    internal DesktopWindowPlacement? StartupPlacement { get; set; }
    internal DesktopWindowSession? DesktopSession { get; private set; }

    internal void SetDesktopSession(DesktopWindowSession? session)
    {
        DesktopSession = session;
        Host?.Surface?.SetDesktopSession(session);
    }
}
