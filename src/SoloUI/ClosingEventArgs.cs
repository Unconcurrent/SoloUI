namespace SoloUI;

/// <summary>Lets <c>Window.Closing</c> handlers keep a window open.</summary>
public sealed class ClosingEventArgs : EventArgs
{
    internal ClosingEventArgs()
    {
    }

    /// <summary>Gets or sets whether the window stays open.</summary>
    /// <remarks>A handler may set it after an <see langword="await"/>, such as a question to the user.</remarks>
    public bool Cancel { get; set; }
}
