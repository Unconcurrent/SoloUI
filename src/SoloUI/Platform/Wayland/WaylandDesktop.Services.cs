using SoloUI.Platform.Linux;

namespace SoloUI.Platform.Wayland;

internal sealed partial class WaylandDesktop
{
    TimeProvider ILinuxDesktop.Time => Time;
    LinuxWake ILinuxDesktop.Wake => Wake;
    LinuxDesktopPreferences ILinuxDesktop.Preferences => Preferences;
    bool ILinuxDesktop.HasClipboard => SupportsDataDevice;
    bool ILinuxDesktop.HasInputMethods => SupportsTextInput;

    ILinuxBusPoll? ILinuxDesktop.Bus
    {
        get => Bus;
        set => Bus = value;
    }

    void ILinuxDesktop.UpdatePreferences(in LinuxDesktopPreferences preferences) => UpdatePreferences(preferences);

    ValueTask<Result<string, ClipboardUnavailableException>> ILinuxDesktop.ReadClipboard(CancellationToken cancellationToken) =>
        FocusedDataDevice() is { } device ? device.ReadTextAsync(cancellationToken) : new(new Result<string, ClipboardUnavailableException>(
            ClipboardAuthorityFailure()));

    Result<ClipboardUnavailableException> ILinuxDesktop.SetClipboardText(string text) =>
        FocusedDataDevice() is { } device ? device.SetText(text) : new(ClipboardAuthorityFailure());

    private readonly List<PendingClipboardRead> _clipboardReads = [];

    async ValueTask<Result<string, ClipboardUnavailableException>> ILinuxDesktop.ReadClipboardAfterDialog(
        IPlatformSurface owner, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed || owner is not WaylandWindowAdapter window || window.Platform.Desktop != this ||
            window.Input is not { } input || !window.HasNativeInput)
        {
            return new(ClipboardAuthorityFailure());
        }

        if (RestoredClipboardDevice(input) is not { } device)
        {
            // The dialog's destruction can be flushed before the owning surface receives its keyboard enter.
            long deadline = (long)Int128.Min(long.MaxValue, (Int128)Time.GetTimestamp() + (Int128)Time.TimestampFrequency * 3);
            var pending = new PendingClipboardRead(input, deadline);
            _clipboardReads.Add(pending);
            try
            {
                if (!await pending.Completion.Task.WaitAsync(cancellationToken)) { return new(ClipboardAuthorityFailure()); }
            }
            finally
            {
                _clipboardReads.Remove(pending);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (RestoredClipboardDevice(input) is not { } restored) { return new(ClipboardAuthorityFailure()); }
            device = restored;
        }

        return await device.ReadTextAsync(cancellationToken);
    }

    internal void ResumeClipboardReads()
    {
        if (_clipboardReads.Count == 0) { return; }
        long now = Time.GetTimestamp();
        for (int index = _clipboardReads.Count - 1; index >= 0; index--)
        {
            var pending = _clipboardReads[index];
            bool expired = pending.Deadline <= now || !pending.Owner.IsRegistered(InputSurfaces);
            bool ready = !expired && RestoredClipboardDevice(pending.Owner) is not null;
            if (!expired && !ready) { continue; }
            _clipboardReads.RemoveAt(index);
            pending.Completion.TrySetResult(ready);
        }
    }

    private long ClipboardReadDeadline
    {
        get
        {
            long deadline = long.MaxValue;
            foreach (var pending in _clipboardReads) { deadline = Math.Min(deadline, pending.Deadline); }
            return deadline;
        }
    }

    private void RetireClipboardReads()
    {
        foreach (var pending in _clipboardReads) { pending.Completion.TrySetResult(false); }
        _clipboardReads.Clear();
    }

    private WaylandDataDevice? RestoredClipboardDevice(WaylandInputSurface owner)
    {
        if (_disposed || !owner.IsRegistered(InputSurfaces)) { return null; }
        foreach (var seat in Seats)
        {
            if (seat.KeyboardFocus == owner.Handle && seat.DataDevice is { SelectionKnown: true } device) { return device; }
        }
        return null;
    }

    private sealed record PendingClipboardRead(WaylandInputSurface Owner, long Deadline)
    {
        internal TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private WaylandDataDevice? FocusedDataDevice()
    {
        foreach (var seat in Seats)
        {
            if (seat.KeyboardFocus != 0 && seat.DataDevice is { } device) { return device; }
        }
        return null;
    }

    private static ClipboardUnavailableException ClipboardAuthorityFailure() =>
        new("Clipboard access requires a focused seat with an available native data device.");
}
