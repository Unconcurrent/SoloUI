namespace SoloUI;

/// <summary>How an attempt to show a window ended.</summary>
internal enum WindowShowing
{
    /// <summary>The window is shown.</summary>
    Shown,

    /// <summary>Application code run while measuring it closed, disposed or reshowed it or its owner; nothing remains.</summary>
    Abandoned,

    /// <summary>The system refused to create the window.</summary>
    Refused,
}
