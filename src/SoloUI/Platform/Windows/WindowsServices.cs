namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsServices(WindowsPlatform platform) : IPlatformServices, IDisposable
{
    private readonly WindowsFonts _fonts = new();
    private WindowsStatusItems? _statusItems;

    private WindowsStatusItems StatusArea => _statusItems ??= new WindowsStatusItems(platform);
    public IDesktopStatusItems StatusItems => StatusArea;
    public IDesktopNotifications DesktopNotifications => StatusArea;
    internal bool DispatchStatus(nint window, uint message, nuint wParam, nint lParam) =>
        _statusItems?.Dispatch(window, message, wParam, lParam) == true;

    public ApplicationCapabilities Capabilities => new(true, true, true, true);

    public long RetainedFallbackBytes => _fonts.RetainedBytes;

    public FontFallbackCandidates GetFallbackFaces(FontQuery query) => _fonts.Fallback(query);
    public IReadOnlyList<SystemFontFace> GetFamilyFaces(string family) => WindowsFonts.Family(family);

    public IReadOnlyList<string> GetFontFamilyNames() => WindowsFonts.FamilyNames();

    public void Dispose()
    {
        _statusItems?.Dispose();
        _fonts.Dispose();
    }

    public ValueTask<Result<IReadOnlyList<string>, Exception>> ShowOpenFileDialogAsync(
        IPlatformWindow owner, FileDialogOptions options) => ScheduleDialog(owner, options, save: false);

    public async ValueTask<Result<string, Exception>> ShowSaveFileDialogAsync(IPlatformWindow owner, FileDialogOptions options)
    {
        var result = await ScheduleDialog(owner, options, save: true);
        return result.IsSuccess ? new Result<string, Exception>(result.Value[0]) : new(result.Error);
    }

    private async ValueTask<Result<IReadOnlyList<string>, Exception>> ScheduleDialog(
        IPlatformWindow owner, FileDialogOptions options, bool save)
    {
        if (owner is not WindowsWindow window || window.Handle == 0)
        {
            return new(new OperationCanceledException());
        }

        var dialog = new WindowsFileDialog(window, options, save);
        using var cancellation = options.CancellationToken.Register(platform.Wake);
        platform.Enqueue(dialog);
        return await dialog.Completion;
    }

    public ValueTask<Result<Exception>> OpenUrlAsync(Uri url, CancellationToken cancellationToken = default)
    {
        var request = new OpenUrl(url, cancellationToken);
        platform.Enqueue(request);
        return request.Completion;
    }

    private sealed class OpenUrl(Uri url, CancellationToken token) : WindowsPlatform.NativeOperation
    {
        private readonly TaskCompletionSource<Result<Exception>> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal ValueTask<Result<Exception>> Completion => new(_completion.Task);
        internal override bool CanRun => !token.IsCancellationRequested;

        internal override void Run()
        {
            var accepted = Win32.ShellExecute(0, "open", url.AbsoluteUri, 0, 0, 1);
            _completion.SetResult(accepted > 32 ? default : new(new PlatformException($"ShellExecuteW refused the URL ({accepted}).")));
        }

        internal override void CancelPending() => _completion.TrySetResult(new(new OperationCanceledException(token)));
        internal override void CancelActive()
        {
        }
    }
}
