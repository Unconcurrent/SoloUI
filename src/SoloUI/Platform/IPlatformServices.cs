namespace SoloUI.Platform;

/// <summary>System services each backend provides.</summary>
/// <remarks>
/// Asynchronous services complete as their own turns, never inline inside a sink call (see <see cref="IPlatform.Wait"/>).
/// Expected failures are returned: <see cref="OperationCanceledException"/> when the user cancels a dialog,
/// <see cref="ClipboardUnavailableException"/> for the clipboard and <see cref="PlatformException"/> when a service
/// is unavailable on this system.
/// </remarks>
internal interface IPlatformServices
{
    /// <summary>Gets the support this service provider implements.</summary>
    ApplicationCapabilities Capabilities { get; }
    IDesktopNotifications? DesktopNotifications => null;
    IDesktopStatusItems? StatusItems => null;
    IMimeClipboard? MimeClipboard => null;
    IAudioOutputProvider? AudioOutput => null;
    IMediaSessionProvider? MediaSession => null;

    /// <summary>Reads clipboard text or returns its typed refusal or cancellation.</summary>
    ValueTask<Result<string, Exception>> GetClipboardTextAsync(CancellationToken cancellationToken = default);

    ValueTask<Result<string, Exception>> GetClipboardTextAsync(IPlatformSurface? source, CancellationToken cancellationToken) =>
        GetClipboardTextAsync(cancellationToken);

    // A closing native dialog can release keyboard focus before the compositor restores it to its owner.
    ValueTask<Result<string, Exception>> GetClipboardTextAfterDialogAsync(IPlatformSurface owner, CancellationToken cancellationToken) =>
        GetClipboardTextAsync(cancellationToken);

    /// <summary>Puts <paramref name="text"/> on the clipboard, owned by the application until another program replaces it.</summary>
    /// <param name="text">The text to place.</param>
    /// <returns>Success, or the failure.</returns>
    /// <remarks>
    /// Setting the clipboard works from any code, after an await or from a timer too, so it names no originating input.
    /// Where the system needs an input serial, as Wayland does, the backend uses the most recent serial the application
    /// received on the seat that has keyboard focus, and returns <see cref="ClipboardUnavailableException"/> when the
    /// application has no keyboard focus or no usable serial. Popups, interactive moves and resizes and drags keep their
    /// exact <see cref="InputOrigin"/> rule.
    /// </remarks>
    Result<ClipboardUnavailableException> SetClipboardText(string text);

    // An offer can complete asynchronously on providers that need a browser permission decision.
    ValueTask<Result<Exception>> SetClipboardTextAsync(string text, IPlatformSurface? source)
    {
        var result = SetClipboardText(text);
        return new(result.IsSuccess ? default : new Result<Exception>(result.Error));
    }

    /// <summary>Shows the system dialog for choosing existing files, above <paramref name="owner"/>.</summary>
    /// <param name="owner">The window the dialog belongs to.</param>
    /// <param name="options">The dialog settings.</param>
    /// <returns>The chosen absolute paths, never empty, or the failure.</returns>
    ValueTask<Result<IReadOnlyList<string>, Exception>> ShowOpenFileDialogAsync(IPlatformWindow owner, FileDialogOptions options);

    /// <summary>Shows the system dialog for choosing where to save a file, above <paramref name="owner"/>.</summary>
    /// <param name="owner">The window the dialog belongs to.</param>
    /// <param name="options">The dialog settings; <see cref="FileDialogOptions.AllowMultiple"/> is ignored.</param>
    /// <returns>The chosen absolute path, or the failure.</returns>
    ValueTask<Result<string, Exception>> ShowSaveFileDialogAsync(IPlatformWindow owner, FileDialogOptions options);

    /// <summary>Opens <paramref name="url"/> with the system's default handler, such as the web browser.</summary>
    /// <param name="url">An absolute URL.</param>
    /// <param name="cancellationToken">Requests cancellation before acceptance.</param>
    /// <returns>Success once the system accepted the request, or the failure.</returns>
    ValueTask<Result<Exception>> OpenUrlAsync(Uri url, CancellationToken cancellationToken = default);

    /// <summary>Lists the installed font faces to try, in order, for text the bundled fonts do not cover.</summary>
    /// <param name="query">The requested family, weight, style and language.</param>
    /// <returns>The faces in preference order, possibly empty. Called rarely; the text stack caches the answer.</returns>
    FontFallbackCandidates GetFallbackFaces(FontQuery query);

    /// <summary>Gets the cost of shared fallback metadata owned by the provider.</summary>
    long RetainedFallbackBytes => 0;

    /// <summary>Lists the installed faces of exactly the family <paramref name="family"/>, with no substitution.</summary>
    /// <param name="family">A literal family name, compared case-insensitively; generic names such as sans-serif are not families.</param>
    /// <returns>
    /// Every face of that family once, in the system catalog's order; empty when the family is missing, the name is blank or
    /// the catalog cannot be read. Cold and synchronous, opening no font file; the text stack caches the answer.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="family"/> is <see langword="null"/>.</exception>
    IReadOnlyList<SystemFontFace> GetFamilyFaces(string family);

    IReadOnlyList<string> GetFontFamilyNames() => [];
}

/// <summary>Settings of a file dialog.</summary>
/// <param name="Title">The dialog title, or <see langword="null"/> for the system default.</param>
/// <param name="Filters">The file type choices; empty shows every file.</param>
/// <param name="InitialDirectory">The absolute directory shown first, or <see langword="null"/> for the system default.</param>
/// <param name="SuggestedName">The file name proposed in a save dialog, or <see langword="null"/>.</param>
/// <param name="AllowMultiple">Whether an open dialog lets the user choose several files.</param>
internal sealed record FileDialogOptions(
    string? Title,
    IReadOnlyList<FileDialogFilter> Filters,
    string? InitialDirectory,
    string? SuggestedName,
    bool AllowMultiple)
{
    internal CancellationToken CancellationToken { get; init; }
}

/// <summary>One installed font face: a file and, for a font collection, the face within it.</summary>
/// <param name="Path">The absolute path of the font file.</param>
/// <param name="FaceIndex">The face index within a collection file such as a .ttc; 0 for single-face files.</param>
/// <remarks>Two entries for the same file with different indices are different faces.</remarks>
internal readonly record struct SystemFontFace(string Path, int FaceIndex)
{
    // Coverage describes this face and does not give it a separate file or cache identity.
    internal FontCoverage? Coverage { get; init; }

    public bool Equals(SystemFontFace other) => Path == other.Path && FaceIndex == other.FaceIndex;

    public override int GetHashCode() => HashCode.Combine(Path, FaceIndex);
}

/// <summary>The font a fallback search starts from.</summary>
/// <param name="Family">The requested family name.</param>
/// <param name="Weight">The weight, 100 to 900.</param>
/// <param name="Italic">Whether an italic face is wanted.</param>
/// <param name="Language">The BCP 47 language of the text, or <see langword="null"/> when unknown.</param>
internal readonly record struct FontQuery(string Family, int Weight, bool Italic, string? Language);
