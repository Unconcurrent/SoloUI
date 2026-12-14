using SoloUI.Platform;

namespace SoloUI;

/// <summary>One file type choice in a file dialog, such as SoloDB databases with the pattern *.solodb.</summary>
public sealed record FileDialogFilter
{
    /// <summary>Creates a file type choice.</summary>
    /// <param name="name">The name shown.</param>
    /// <param name="patterns">The file name patterns, at least one.</param>
    /// <exception cref="ArgumentNullException">The name, the patterns or one of them is null.</exception>
    /// <exception cref="ArgumentException">No pattern is given, or one is empty.</exception>
    public FileDialogFilter(string name, params IReadOnlyList<string> patterns)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(patterns);
        if (patterns.Count == 0)
        {
            throw new ArgumentException("A filter needs at least one pattern.", nameof(patterns));
        }

        foreach (var pattern in patterns)
        {
            ArgumentException.ThrowIfNullOrEmpty(pattern, nameof(patterns));
        }

        Name = name;
        Patterns = [.. patterns];
    }

    /// <summary>Gets the name shown.</summary>
    public string Name { get; }

    /// <summary>Gets the file name patterns.</summary>
    public IReadOnlyList<string> Patterns { get; }
}

/// <summary>Settings of a dialog for choosing files to open.</summary>
public sealed record OpenFileOptions
{
    /// <summary>Gets the dialog title, or null for the system's.</summary>
    public string? Title { get; init; }

    /// <summary>Gets the file type choices; empty shows every file.</summary>
    public IReadOnlyList<FileDialogFilter> Filters { get; init; } = [];

    /// <summary>Gets the absolute directory shown first, or null for the system's choice.</summary>
    public string? InitialDirectory { get; init; }
}

/// <summary>Settings of a dialog for choosing where to save a file.</summary>
public sealed record SaveFileOptions
{
    /// <summary>Gets the dialog title, or null for the system's.</summary>
    public string? Title { get; init; }

    /// <summary>Gets the file type choices; empty shows every file.</summary>
    public IReadOnlyList<FileDialogFilter> Filters { get; init; } = [];

    /// <summary>Gets the absolute directory shown first, or null for the system's choice.</summary>
    public string? InitialDirectory { get; init; }

    /// <summary>Gets the file name proposed, or null.</summary>
    public string? SuggestedName { get; init; }
}

/// <summary>The system dialog for choosing files to open (sections 5 and 21).</summary>
/// <remarks>
/// The dialog belongs to a shown window, which takes no input until it closes, on every outcome. A cancelled dialog is an
/// <see cref="OperationCanceledException"/>, a system failure a <see cref="PlatformException"/>; a path is never null.
/// </remarks>
public static class OpenFileDialog
{
    /// <summary>Lets the user choose one file to open.</summary>
    /// <param name="owner">The shown window the dialog belongs to.</param>
    /// <returns>The absolute path, or the cancellation or failure.</returns>
    /// <exception cref="InvalidOperationException">The window is not shown, or already has a file dialog open.</exception>
    public static ValueTask<Result<string, Exception>> ShowAsync(Window owner) => ShowAsync(owner, new OpenFileOptions());

    /// <summary>Lets the user choose one file to open, with <paramref name="options"/>.</summary>
    /// <param name="owner">The shown window the dialog belongs to.</param>
    /// <param name="options">The dialog settings.</param>
    /// <returns>The absolute path, or the cancellation or failure.</returns>
    /// <exception cref="InvalidOperationException">The window is not shown, or already has a file dialog open.</exception>
    public static ValueTask<Result<string, Exception>> ShowAsync(Window owner, OpenFileOptions options) =>
        FirstAsync(ShowCoreAsync(owner, options, multiple: false));

    /// <summary>Lets the user choose one or more files to open.</summary>
    /// <param name="owner">The shown window the dialog belongs to.</param>
    /// <returns>The absolute paths, at least one, or the cancellation or failure.</returns>
    /// <exception cref="InvalidOperationException">The window is not shown, or already has a file dialog open.</exception>
    public static ValueTask<Result<IReadOnlyList<string>, Exception>> ShowMultipleAsync(Window owner) =>
        ShowMultipleAsync(owner, new OpenFileOptions());

    /// <summary>Lets the user choose one or more files to open, with <paramref name="options"/>.</summary>
    /// <param name="owner">The shown window the dialog belongs to.</param>
    /// <param name="options">The dialog settings.</param>
    /// <returns>The absolute paths, at least one, or the cancellation or failure.</returns>
    /// <exception cref="InvalidOperationException">The window is not shown, or already has a file dialog open.</exception>
    public static ValueTask<Result<IReadOnlyList<string>, Exception>> ShowMultipleAsync(Window owner, OpenFileOptions options) =>
        AtLeastOneAsync(ShowCoreAsync(owner, options, multiple: true));

    internal static ValueTask<Result<IReadOnlyList<string>, Exception>> ShowCoreAsync(
        Window owner, OpenFileOptions options, bool multiple, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(options);
        var request = new FileDialogOptions(options.Title, options.Filters, options.InitialDirectory, SuggestedName: null, multiple)
        {
            CancellationToken = cancellationToken,
        };
        return FileDialogModal.RunAsync(
            owner, request, static (services, native, settings) => services.ShowOpenFileDialogAsync(native, settings));
    }

    // The checks and the request run at the call, so a refusal throws there; only the answer is awaited.
    private static async ValueTask<Result<string, Exception>> FirstAsync(ValueTask<Result<IReadOnlyList<string>, Exception>> pending)
    {
        var chosen = await pending;
        if (!chosen.IsSuccess)
        {
            return new Result<string, Exception>(chosen.Error);
        }

        // Edge case: a backend answering with no path has failed, since cancellation is reported as such.
        return chosen.Value.Count > 0 ? new Result<string, Exception>(chosen.Value[0]) : NoPath<string>();
    }

    private static async ValueTask<Result<IReadOnlyList<string>, Exception>> AtLeastOneAsync(
        ValueTask<Result<IReadOnlyList<string>, Exception>> pending)
    {
        var chosen = await pending;
        return !chosen.IsSuccess || chosen.Value.Count > 0 ? chosen : NoPath<IReadOnlyList<string>>();
    }

    internal static Result<T, Exception> NoPath<T>() =>
        new(new PlatformException("The system file dialog returned no file."));
}

/// <summary>The system dialog for choosing where to save a file (sections 5 and 21).</summary>
/// <remarks>
/// The dialog belongs to a shown window, which takes no input until it closes, on every outcome. A cancelled dialog is an
/// <see cref="OperationCanceledException"/>, a system failure a <see cref="PlatformException"/>; a path is never null.
/// </remarks>
public static class SaveFileDialog
{
    /// <summary>Lets the user choose where to save a file.</summary>
    /// <param name="owner">The shown window the dialog belongs to.</param>
    /// <returns>The absolute path, or the cancellation or failure.</returns>
    /// <exception cref="InvalidOperationException">The window is not shown, or already has a file dialog open.</exception>
    public static ValueTask<Result<string, Exception>> ShowAsync(Window owner) => ShowAsync(owner, new SaveFileOptions());

    /// <summary>Lets the user choose where to save a file, with <paramref name="options"/>.</summary>
    /// <param name="owner">The shown window the dialog belongs to.</param>
    /// <param name="options">The dialog settings.</param>
    /// <returns>The absolute path, or the cancellation or failure.</returns>
    /// <exception cref="InvalidOperationException">The window is not shown, or already has a file dialog open.</exception>
    public static ValueTask<Result<string, Exception>> ShowAsync(Window owner, SaveFileOptions options)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(options);
        var request = new FileDialogOptions(
            options.Title, options.Filters, options.InitialDirectory, options.SuggestedName, AllowMultiple: false);
        return PathAsync(FileDialogModal.RunAsync(
            owner, request, static (services, native, settings) => services.ShowSaveFileDialogAsync(native, settings)));
    }

    // The checks and the request run at the call, so a refusal throws there; only the answer is awaited.
    private static async ValueTask<Result<string, Exception>> PathAsync(ValueTask<Result<string, Exception>> pending)
    {
        var chosen = await pending;
        return !chosen.IsSuccess || !string.IsNullOrEmpty(chosen.Value) ? chosen : OpenFileDialog.NoPath<string>();
    }
}

// Shows a native file dialog while its owner is blocked, restoring the owner on every outcome.
internal static class FileDialogModal
{
    public static ValueTask<Result<T, Exception>> RunAsync<T>(
        Window owner,
        FileDialogOptions request,
        Func<IPlatformServices, IPlatformWindow, FileDialogOptions, ValueTask<Result<T, Exception>>> show)
    {
        if (owner.Host is not { Surface: { } native } host)
        {
            throw new InvalidOperationException("A file dialog belongs to a shown window.");
        }

        if (owner.IsFileDialogOpen)
        {
            throw new InvalidOperationException("The window already has a file dialog open.");
        }

        // Marked first, so a capture callback run while blocking begins cannot open a second dialog on this window.
        owner.IsFileDialogOpen = true;
        try
        {
            owner.BeginModal();
        }
        catch
        {
            // Edge case: blocking failed and undid itself; the window may open a dialog later.
            owner.IsFileDialogOpen = false;
            throw;
        }

        ValueTask<Result<T, Exception>> pending;
        try
        {
            if (owner.Host != host || request.CancellationToken.IsCancellationRequested)
            {
                // Edge case: a callback while blocking began closed or disposed the window; the dialog never shows.
                End(owner);
                return new ValueTask<Result<T, Exception>>(new Result<T, Exception>(new OperationCanceledException()));
            }

            pending = show(host.Application.Platform.Services, native, request);
        }
        catch
        {
            End(owner);
            throw;
        }

        return AwaitAsync(owner, pending);
    }

    private static async ValueTask<Result<T, Exception>> AwaitAsync<T>(Window owner, ValueTask<Result<T, Exception>> pending)
    {
        try
        {
            return await pending;
        }
        finally
        {
            End(owner);
        }
    }

    private static void End(Window owner)
    {
        owner.IsFileDialogOpen = false;
        owner.EndModal();
    }
}
