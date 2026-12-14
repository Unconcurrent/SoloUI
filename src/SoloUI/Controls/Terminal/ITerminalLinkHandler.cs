namespace SoloUI.Controls.Terminal;

/// <summary>Resolves visible file paths and opens links on behalf of a terminal control.</summary>
public interface ITerminalLinkHandler
{
    /// <summary>Resolves one visible path against the session directory.</summary>
    /// <param name="path">The exact visible token.</param>
    /// <returns>The absolute local file URI, or null if it cannot be opened.</returns>
    Uri? ResolveFile(string path);

    /// <summary>Opens the target of a completed link activation.</summary>
    /// <param name="target">The absolute HTTP, HTTPS or local file URI.</param>
    /// <returns>A task completing after the host handles the request.</returns>
    ValueTask OpenLinkAsync(Uri target);
}

internal interface ITerminalOutputFileLinkHandler : ITerminalLinkHandler
{
    TerminalFileTarget? ResolveFile(string path, string? outputDirectory);
    ValueTask OpenFileAsync(TerminalFileTarget target);
}

internal readonly record struct TerminalFileTarget(Uri Uri, int? Line = null, int? Column = null);
