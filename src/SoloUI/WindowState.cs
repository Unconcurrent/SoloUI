namespace SoloUI;

/// <summary>How a top-level window occupies the screen.</summary>
public enum WindowState
{
    /// <summary>The window has its normal size and can be moved and resized.</summary>
    Normal,

    /// <summary>The window is minimized and not shown.</summary>
    Minimized,

    /// <summary>The window fills the work area of its screen.</summary>
    Maximized,

    /// <summary>The window covers its whole screen without a title bar.</summary>
    FullScreen,
}
