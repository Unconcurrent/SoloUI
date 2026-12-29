using System.Drawing;

namespace SoloUI.Platform;

/// <summary>
/// The single boundary between the framework and one native backend, or the headless test platform.
/// </summary>
/// <remarks>
/// <para>
/// The application owns one instance for its lifetime. Every member except <see cref="Wake"/> is called
/// on the UI thread. The framework never casts a platform object to a backend type and never branches on
/// which backend is running; a behaviour difference between backends is expressed through this contract.
/// </para>
/// <para>
/// Backends call the framework's sinks (<see cref="IPlatformEvents"/> and <see cref="ISurfaceEvents"/>) only
/// on the UI thread and only from inside <see cref="Wait"/>, never while a framework turn runs. Each call
/// copies its payload before returning and does nothing but record the event; routing, ordering and
/// coalescing belong to the framework. The one exception is a blocking native modal loop, such as a Windows file
/// dialog, OLE drag, window move or resize loop, or a macOS modal session: from inside it the backend calls
/// <see cref="IPlatformEvents.RunPassInsideNativeModalLoop"/>, so the application keeps running while the loop blocks.
/// </para>
/// </remarks>
internal interface IPlatform : IDisposable
{
    /// <summary>Gets the clock for every framework timestamp and timer deadline.</summary>
    /// <remarks>
    /// The framework reads only <see cref="TimeProvider.GetTimestamp"/> and <see cref="TimeProvider.TimestampFrequency"/>
    /// and keeps its own timer heap; it never creates timers from this provider. The headless platform supplies a
    /// virtual clock that tests advance.
    /// </remarks>
    TimeProvider Time { get; }

    /// <summary>Gets the current system appearance. Changes arrive through <see cref="IPlatformEvents.AppearanceChanged"/>.</summary>
    SystemAppearance Appearance { get; }

    bool PreferOverlayScrollBars => false;

    /// <summary>Resolves the provider's default theme for its reported appearance.</summary>
    Theme ResolveDefaultTheme(SystemAppearance appearance) => Theme.ForAppearance(appearance);

    /// <summary>
    /// Gets the longest time between two presses of one button that still counts them as successive clicks, the system
    /// setting where the backend can read one; 400 ms otherwise.
    /// </summary>
    TimeSpan DoubleClickTime => TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// Gets how far, in logical units, the pointer may move from a press while successive presses still count as clicks,
    /// the system setting where the backend can read one; 4 otherwise.
    /// </summary>
    float DoubleClickDistance => 4;

    /// <summary>
    /// Gets how far, in logical units, a pressed pointer must move before a drag starts, the system setting where the
    /// backend can read one; 4 otherwise.
    /// </summary>
    float DragThreshold => 4;

    /// <summary>
    /// Gets whether a context menu opens on the right button's release rather than its press, the platform convention:
    /// release on Windows, press on macOS and Linux, which this default follows.
    /// </summary>
    bool ContextMenuOnRelease => false;

    // Opaque native popup surfaces cannot present a transparent framework shadow.
    bool PopupSupportsTransparency => true;

    /// <summary>Gets the system services: clipboard, file dialogs, URLs and font discovery.</summary>
    IPlatformServices Services { get; }

    /// <summary>Connects the framework's platform-wide sink. Called once, before any member other than <see cref="Wake"/>.</summary>
    /// <param name="events">The framework sink for platform-wide events.</param>
    void Start(IPlatformEvents events);

    /// <summary>Configures the native application menu where the platform provides one.</summary>
    void ConfigureApplicationMenu(string name, string version, string? copyright, string credits, Action? checkForUpdates,
        Action? showAbout)
    {
    }

    /// <summary>Projects a fixed menu structure onto a native application menu if available.</summary>
    void ConfigureMenuBar(Controls.MenuBar bar, Action<Controls.MenuItem> activate) { }

    /// <summary>
    /// Blocks until a native event arrives, <see cref="Wake"/> is called or <paramref name="deadline"/> passes, then
    /// translates every native event already available through the sinks and returns.
    /// </summary>
    /// <param name="deadline">
    /// A timestamp of <see cref="Time"/> after which the call returns; <see cref="long.MaxValue"/> waits without a
    /// deadline and a past value only collects what is already available.
    /// </param>
    /// <remarks>
    /// The backend also waits on its own descriptors and deadlines, such as system-service connections and key repeat,
    /// and may return early after handling them. It starts native modal operations requested since the last call, such
    /// as a file dialog, before blocking. Completing a framework task from here must not run its continuation inline:
    /// tasks are created with <see cref="TaskCreationOptions.RunContinuationsAsynchronously"/>, so the continuation
    /// runs later as its own turn through the dispatcher.
    /// </remarks>
    void Wait(long deadline);

    /// <summary>Makes the current or next <see cref="Wait"/> return promptly. Callable from any thread at any time.</summary>
    void Wake();

    /// <summary>Creates a hidden top-level window.</summary>
    /// <param name="options">The initial window settings.</param>
    /// <param name="events">The framework sink for this window's events.</param>
    /// <returns>The window, or a <see cref="PlatformException"/> when the system refused to create it.</returns>
    Result<IPlatformWindow, PlatformException> CreateWindow(WindowOptions options, ISurfaceEvents events);

    /// <summary>Creates and issues the showing of a popup owned by <paramref name="owner"/>, a window or another popup.</summary>
    /// <param name="owner">The surface the popup is attached to and placed relative to.</param>
    /// <param name="placement">The initial placement relative to the owner.</param>
    /// <param name="origin">The actual input that requested a grab, or <see cref="InputOrigin.None"/> without a grab.</param>
    /// <param name="events">The framework sink for this popup's events.</param>
    /// <returns>The issued popup or a failure before showing. Local authority refusal creates no popup or lifecycle events.</returns>
    Result<IPlatformPopup, PlatformException> CreatePopup(
        IPlatformSurface owner, in PopupPlacement placement, InputOrigin origin, ISurfaceEvents events);
}

/// <summary>The framework sink for events that concern the whole application rather than one surface.</summary>
internal interface IPlatformEvents
{
    /// <summary>Records that the system light/dark preference or accent colour changed.</summary>
    /// <param name="appearance">The new appearance.</param>
    void AppearanceChanged(SystemAppearance appearance);

    void ScrollBarStyleChanged() { }

    bool TryQuitShortcut(bool isRepeat) => false;

    /// <summary>Records that the connection to the window system failed; the application cannot continue.</summary>
    /// <param name="error">The failure, returned from <c>Application.Run</c>.</param>
    void ConnectionLost(PlatformException error);

    /// <summary>
    /// Runs one loop pass without waiting, from inside a blocking native modal loop: the events recorded so far as turns,
    /// the dispatcher posts, the due timers and the frames of every ready window.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A backend whose system runs its own loop calls this for each native event the loop delivers to the application,
    /// and from a native timer at the framework's next timer deadline, so timers, posts and frames keep running behind a
    /// file dialog, during a drag and while a window edge is dragged. The resize case runs the resized window's frame
    /// before the native resize callback returns.
    /// </para>
    /// <para>
    /// Wayland and X11 run no blocking modal loops: portals and drags there are asynchronous, so those backends never call
    /// this. A native modal operation requested during such a pass starts after the current modal loop ends.
    /// </para>
    /// <para>
    /// A pass never re-enters itself: a call made while a pass is running, such as a resize message the system sends
    /// while that pass presents, returns at once without doing anything.
    /// </para>
    /// </remarks>
    /// <returns>
    /// The framework's next timer deadline as a timestamp of <see cref="IPlatform.Time"/>, or <see cref="long.MaxValue"/> for
    /// none. Null means the application is stopping and the backend must unwind the modal operation.
    /// </returns>
    long? RunPassInsideNativeModalLoop();
}

/// <summary>The system appearance the Default theme follows.</summary>
/// <param name="IsDark">Whether the system prefers dark interfaces.</param>
/// <param name="Accent">The system accent colour, or <see cref="Color.Empty"/> when the system has none.</param>
internal readonly record struct SystemAppearance(bool IsDark, Color Accent);
