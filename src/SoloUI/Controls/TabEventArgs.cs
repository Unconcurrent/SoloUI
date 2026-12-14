namespace SoloUI.Controls;

/// <summary>Arguments of <see cref="TabView.TabClosing"/>: the page about to close, and whether to keep it.</summary>
/// <param name="page">The page the user asked to close.</param>
public sealed class TabClosingEventArgs(TabPage page) : EventArgs
{
    /// <summary>Gets the page the user asked to close.</summary>
    public TabPage Page { get; } = page;

    /// <summary>Gets or sets whether the page stays open.</summary>
    public bool Cancel { get; set; }
}

/// <summary>Arguments of <see cref="TabView.TabClosed"/>: the page removed, which is detached and not disposed.</summary>
/// <param name="page">The page removed.</param>
public sealed class TabClosedEventArgs(TabPage page) : EventArgs
{
    /// <summary>Gets the page removed.</summary>
    public TabPage Page { get; } = page;
}
