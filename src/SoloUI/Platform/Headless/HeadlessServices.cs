namespace SoloUI.Platform.Headless;

/// <summary>In-memory system services whose answers the test controls.</summary>
/// <remarks>
/// Asynchronous answers complete through tasks created with <see cref="TaskCreationOptions.RunContinuationsAsynchronously"/>
/// at the next <see cref="HeadlessPlatform.Wait"/>, or when the test calls <see cref="CompletePending"/>, so their
/// continuations run as their own turns, as on a real system.
/// </remarks>
internal sealed class HeadlessServices : IPlatformServices
{
    private readonly Queue<Result<IReadOnlyList<string>, Exception>> _openAnswers = new();
    private readonly Queue<Result<string, Exception>> _saveAnswers = new();
    private readonly List<PendingAnswer> _pending = [];
    private bool _shutDown;

    public IDesktopNotifications? DesktopNotifications { get; set; }
    public IDesktopStatusItems? StatusItems { get; set; }
    public IMimeClipboard? MimeClipboard { get; set; }
    public IAudioOutputProvider? AudioOutput { get; set; }
    public IMediaSessionProvider? MediaSession { get; set; }

    /// <summary>Gets or sets the clipboard text.</summary>
    public string ClipboardText { get; set; } = string.Empty;

    /// <summary>Gets or sets whether the clipboard refuses access, as when another program holds it.</summary>
    public bool ClipboardUnavailable { get; set; }

    /// <summary>Gets or sets whether this backend supports a text clipboard.</summary>
    public bool ClipboardSupported { get; set; } = true;

    /// <summary>Gets the URLs the framework opened, in order.</summary>
    public List<Uri> OpenedUrls { get; } = [];

    /// <summary>Gets the fallback faces the framework receives.</summary>
    public List<SystemFontFace> FallbackFaces { get; } = [];

    /// <summary>Gets the installed families and their faces, keyed case-insensitively, as the test sets them up.</summary>
    public Dictionary<string, List<SystemFontFace>> FamilyFaces { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets how many family queries the framework made, so a test can prove the answers are cached.</summary>
    public int FamilyQueryCount { get; private set; }

    /// <summary>Gets the owners of the file dialogs shown, in order.</summary>
    public List<IPlatformWindow> DialogOwners { get; } = [];

    /// <summary>Gets the number of answers waiting for <see cref="CompletePending"/>.</summary>
    public int PendingCount => _pending.Count;

    /// <summary>Queues the answer of the next open dialog; without one, the dialog is cancelled.</summary>
    public void AnswerOpenDialog(Result<IReadOnlyList<string>, Exception> answer) => _openAnswers.Enqueue(answer);

    /// <summary>Queues the answer of the next save dialog; without one, the dialog is cancelled.</summary>
    public void AnswerSaveDialog(Result<string, Exception> answer) => _saveAnswers.Enqueue(answer);

    /// <summary>Delivers every waiting answer, in the order the requests were made.</summary>
    public void CompletePending()
    {
        var pending = _pending.ToArray();
        _pending.Clear();
        foreach (var answer in pending)
        {
            answer.Complete();
        }
    }

    /// <summary>Cancels the waiting dialog answers of <paramref name="owner"/>, as a system does when the owner goes away.</summary>
    internal void CancelFor(HeadlessSurface owner)
    {
        for (var index = _pending.Count - 1; index >= 0; index--)
        {
            if (_pending[index].Owner == owner)
            {
                var answer = _pending[index];
                _pending.RemoveAt(index);
                answer.Cancel();
            }
        }
    }

    /// <summary>Cancels every waiting answer, when the platform shuts down, so no awaiter waits forever.</summary>
    internal void CancelAll()
    {
        _shutDown = true;
        var pending = _pending.ToArray();
        _pending.Clear();
        foreach (var answer in pending)
        {
            answer.Cancel();
        }
    }

    /// <inheritdoc/>
    public ApplicationCapabilities Capabilities => new(ClipboardSupported, FileDialogs: true, OpenUrl: true, InputMethods: true);

    /// <inheritdoc/>
    public ValueTask<Result<string, Exception>> GetClipboardTextAsync(CancellationToken cancellationToken = default)
    {
        var answer = ClipboardUnavailable || !ClipboardSupported
            ? new Result<string, Exception>(new ClipboardUnavailableException("The clipboard is held."))
            : new Result<string, Exception>(ClipboardText);
        var shutdown = new Result<string, Exception>(new ClipboardUnavailableException("The platform shut down."));
        var cancelled = new Result<string, Exception>(new OperationCanceledException(cancellationToken));
        return Later(owner: null, answer, shutdown, cancelled, cancellationToken);
    }

    /// <inheritdoc/>
    public Result<ClipboardUnavailableException> SetClipboardText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        // After shutdown nothing changes: the clipboard is gone with the platform.
        if (_shutDown || ClipboardUnavailable || !ClipboardSupported)
        {
            return new Result<ClipboardUnavailableException>(new ClipboardUnavailableException("The clipboard is held."));
        }

        ClipboardText = text;
        return default;
    }

    /// <inheritdoc/>
    public ValueTask<Result<IReadOnlyList<string>, Exception>> ShowOpenFileDialogAsync(IPlatformWindow owner, FileDialogOptions options)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(options);
        var cancelled = new Result<IReadOnlyList<string>, Exception>(new OperationCanceledException());
        if (!IsLive(owner))
        {
            return Later(owner as HeadlessSurface, cancelled, cancelled);
        }

        DialogOwners.Add(owner);
        var answer = _openAnswers.TryDequeue(out var queued) ? queued : cancelled;
        return Later(owner as HeadlessSurface, answer, cancelled, cancelled, options.CancellationToken);
    }

    /// <inheritdoc/>
    public ValueTask<Result<string, Exception>> ShowSaveFileDialogAsync(IPlatformWindow owner, FileDialogOptions options)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(options);
        var cancelled = new Result<string, Exception>(new OperationCanceledException());
        if (!IsLive(owner))
        {
            return Later(owner as HeadlessSurface, cancelled, cancelled);
        }

        DialogOwners.Add(owner);
        var answer = _saveAnswers.TryDequeue(out var queued) ? queued : cancelled;
        return Later(owner as HeadlessSurface, answer, cancelled);
    }

    /// <inheritdoc/>
    public ValueTask<Result<Exception>> OpenUrlAsync(Uri url, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri)
        {
            var invalid = new Result<Exception>(new ArgumentException("The URL must be absolute.", nameof(url)));
            return Later(owner: null, invalid, invalid);
        }

        var shutDown = new Result<Exception>(new PlatformException("The platform shut down."));
        if (_shutDown)
        {
            return Later(owner: null, shutDown, shutDown);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return new ValueTask<Result<Exception>>(new Result<Exception>(new OperationCanceledException(cancellationToken)));
        }

        OpenedUrls.Add(url);
        return Later(owner: null, default(Result<Exception>), shutDown);
    }

    /// <inheritdoc/>
    public FontFallbackCandidates GetFallbackFaces(FontQuery query) => new(FallbackFaces.ToArray());

    /// <inheritdoc/>
    public IReadOnlyList<string> GetFontFamilyNames() => FamilyFaces.Keys.ToArray();

    public IReadOnlyList<SystemFontFace> GetFamilyFaces(string family)
    {
        ArgumentNullException.ThrowIfNull(family);
        FamilyQueryCount++;

        // A copy, so later changes the test makes to its map never alter an answer the framework already holds.
        return !string.IsNullOrWhiteSpace(family) && FamilyFaces.TryGetValue(family, out var faces) ? [.. faces] : [];
    }

    // A request counts only while the platform runs and its owner window lives; otherwise it is answered as cancelled.
    private bool IsLive(IPlatformWindow owner) => !_shutDown && owner is not HeadlessSurface { IsDisposed: true };

    private ValueTask<T> Later<T>(HeadlessSurface? owner, T answer, T cancelled) =>
        Later(owner, answer, cancelled, cancelled, CancellationToken.None);

    private ValueTask<T> Later<T>(HeadlessSurface? owner, T answer, T cancelled, T requestedCancellation, CancellationToken token)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_shutDown || owner is { IsDisposed: true })
        {
            // Edge case: asked after the platform or the owner ended. Nothing would ever answer, so it is cancelled now.
            completion.SetResult(cancelled);
            return new ValueTask<T>(completion.Task);
        }

        _pending.Add(new PendingAnswer(owner,
            () => completion.SetResult(token.IsCancellationRequested ? requestedCancellation : answer),
            () => completion.SetResult(cancelled)));
        return new ValueTask<T>(completion.Task);
    }

    private sealed record PendingAnswer(HeadlessSurface? Owner, Action Complete, Action Cancel);
}
