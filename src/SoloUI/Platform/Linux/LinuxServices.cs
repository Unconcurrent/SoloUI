using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

// Owns the cold font catalog and native portal interactions of this application.
[SupportedOSPlatform("linux")]
internal sealed partial class LinuxServices : IPlatformServices, IDesktopStatusItems, IDisposable
{
    public ApplicationCapabilities Capabilities => new(
        ClipboardText: _desktop?.HasClipboard == true, FileDialogs: true, OpenUrl: true,
        InputMethods: _desktop?.HasInputMethods == true);

    public IDesktopNotifications? DesktopNotifications
    {
        get
        {
            EndDisconnectedPortal();
            if (_notifications is null && !_disposed && _desktop is { } desktop) { ConnectPortal(desktop); }
            return _notifications;
        }
    }

    public IDesktopStatusItems StatusItems => this;

    ValueTask<Result<IPlatformStatusItem, PlatformException>> IDesktopStatusItems.CreateAsync(
        StatusItemSnapshot snapshot, Action<long, int> invoke) =>
        _desktop is { } desktop ? LinuxStatusItem.CreateAsync(desktop.Time, _busPoll, snapshot, invoke)
            : new(new Result<IPlatformStatusItem, PlatformException>(new PlatformException("The Linux desktop is unavailable.")));

    private LinuxServices()
    {
    }

    internal static (IPlatformServices Services, SystemAppearance Appearance) Create() => (new LinuxServices(), default);

    public long RetainedFallbackBytes => _fonts?.RetainedFallbackBytes ?? 0;

    public FontFallbackCandidates GetFallbackFaces(FontQuery query)
    {
        EnsureFonts();
        if (_fonts is null)
        {
            return new(Array.Empty<SystemFontFace>());
        }

        return _fonts.GetFallbackFaces(query);
    }

    public IReadOnlyList<string> GetFontFamilyNames()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureFonts();
        return _fonts?.FamilyNames() ?? [];
    }

    public IReadOnlyList<SystemFontFace> GetFamilyFaces(string family)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(family);
        if (string.IsNullOrWhiteSpace(family))
        {
            return Array.Empty<SystemFontFace>();
        }

        EnsureFonts();
        if (_fonts is null)
        {
            return Array.Empty<SystemFontFace>();
        }

        var result = _fonts.GetFamilyFaces(family);
        return result.IsSuccess ? result.Value : Array.Empty<SystemFontFace>();
    }

    public ValueTask<Result<IReadOnlyList<string>, Exception>> ShowOpenFileDialogAsync(
        IPlatformWindow owner, FileDialogOptions options)
    {
        var created = StartFileDialog(owner, options, save: false);
        return created.IsSuccess ? created.Value.OpenCompletion : new(new Result<IReadOnlyList<string>, Exception>(created.Error));
    }

    public ValueTask<Result<string, Exception>> ShowSaveFileDialogAsync(IPlatformWindow owner, FileDialogOptions options)
    {
        var created = StartFileDialog(owner, options, save: true);
        return created.IsSuccess ? created.Value.SaveCompletionAsync() : new(new Result<string, Exception>(created.Error));
    }

    private Result<LinuxFileDialog, Exception> StartFileDialog(
        IPlatformWindow owner, FileDialogOptions options, bool save)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(options);
        if (owner is not ILinuxWindow window || !ReferenceEquals(window.Desktop, _desktop))
        {
            return new(new PlatformException("The file dialog owner is not on this display."));
        }

        if (window.IsDisposed)
        {
            return new(new OperationCanceledException());
        }

        var portal = PortalForRequest(window.Desktop);
        if (!portal.IsSuccess)
        {
            return new(portal.Error);
        }

        foreach (var active in _interactions)
        {
            if (active is LinuxFileDialog dialog && !dialog.Finished && ReferenceEquals(dialog.Owner, window))
            {
                throw new InvalidOperationException("The owner already has an active file dialog.");
            }
        }

        FileDialogOptions snapshot = SnapshotOptions(options);
        var exported = window.ExportPortalParent();
        if (!exported.IsSuccess)
        {
            return new(exported.Error);
        }

        bool transferred = false;
        try
        {
            var dialog = new LinuxFileDialog(portal.Value, window, exported.Value, snapshot, save);
            _interactions.Add(dialog);
            transferred = true;
            return new(dialog);
        }
        finally
        {
            if (!transferred)
            {
                exported.Value.Dispose();
            }
        }
    }

    private static FileDialogOptions SnapshotOptions(FileDialogOptions options)
    {
        ArgumentNullException.ThrowIfNull(options.Filters);
        if (options.Title?.Contains('\0', StringComparison.Ordinal) == true
            || options.SuggestedName?.Contains('\0', StringComparison.Ordinal) == true)
        {
            throw new ArgumentException("Dialog text cannot contain NUL.", nameof(options));
        }

        var filters = new FileDialogFilter[options.Filters.Count];
        for (int index = 0; index < filters.Length; index++)
        {
            var filter = options.Filters[index];
            ArgumentNullException.ThrowIfNull(filter);
            if (filter.Name.Contains('\0', StringComparison.Ordinal)
                || filter.Patterns.Any(static pattern => pattern.Contains('\0', StringComparison.Ordinal)))
            {
                throw new ArgumentException("File filters cannot contain NUL.", nameof(options));
            }

            filters[index] = new FileDialogFilter(filter.Name, filter.Patterns);
        }

        if (options.InitialDirectory is { } directory
            && (!Path.IsPathFullyQualified(directory) || directory.Contains('\0', StringComparison.Ordinal)))
        {
            throw new ArgumentException("The initial directory must be absolute and contain no NUL.", nameof(options));
        }

        return options with { Filters = filters };
    }

    private void EnsureFonts()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_fontsAttempted)
        {
            _fontsAttempted = true;
            var created = LinuxFontDiscovery.Create();
            _fonts = created.IsSuccess ? created.Value : null;
        }
    }

}
