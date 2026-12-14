using SoloUI.Platform.Linux;
using System.Globalization;

namespace SoloUI.Platform.Wayland;

internal sealed unsafe partial class WaylandDataDevice
{
    internal const string ClipboardMarkerPrefix = "application/x-soloui-selection-";
    private const int _clipboardSourceLimit = 2;
    private readonly List<WaylandDataSource> _clipboardSources = new(_clipboardSourceLimit);
    private readonly WaylandProxy _clipboardSync;
    private WaylandDataOffer? _selection;
    private uint _observationFocusRevision;
    private bool _selectionKnown;

    internal bool SelectionKnown => _selectionKnown;

    internal ValueTask<Result<string, ClipboardUnavailableException>> ReadTextAsync(CancellationToken cancellationToken) =>
        !_selectionKnown
        ? new(new Result<string, ClipboardUnavailableException>(new ClipboardUnavailableException("No selection is available yet.")))
        : _selection?.ReadTextAsync(cancellationToken) ?? new(new Result<string, ClipboardUnavailableException>(string.Empty));

    internal Result<ClipboardUnavailableException> SetText(string text)
    {
        if (!_proxy.IsBound || !_context.HasClipboardSerial)
        {
            return new(new ClipboardUnavailableException("No usable clipboard input authority is available."));
        }

        RemoveRetiredClipboardSources();
        if (_clipboardSync.IsBound || _clipboardSources.Count == _clipboardSourceLimit)
        {
            // If focus moved during the earlier observation, fresh input can start another observation without a new source.
            ObserveClipboard();
            return new(new ClipboardUnavailableException("The compositor has not resolved the previous clipboard offers."));
        }

        string marker = ClipboardMarkerPrefix + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        var created = WaylandDataSource.Create(_connection, _manager, _transfers, LinuxDataPayload.Clipboard(text),
            selectionMarker: marker);
        if (!created.IsSuccess)
        {
            return new(created.Error);
        }

        var source = created.Value;
        bool transferred = false;
        try
        {
            _clipboardSources.Add(source);
            Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
            arguments[0].Pointer = source.Handle;
            arguments[1].Unsigned = _context.ClipboardSerial;
            _proxy.Send((uint)WlDataDeviceRequest.SetSelection, arguments);
            transferred = true;
            ObserveClipboard();
            return default;
        }
        finally
        {
            if (!transferred)
            {
                _clipboardSources.Remove(source);
                source.Dispose();
            }
        }
    }

    private void ObserveClipboard()
    {
        if (!_clipboardSync.IsBound && _connection.TryBindSync(_clipboardSync))
        {
            _observationFocusRevision = _context.ClipboardFocusRevision;
        }
    }

    private void CompleteClipboardObservation()
    {
        _clipboardSync.Destroy();
        if (!_selectionKnown || _observationFocusRevision != _context.ClipboardFocusRevision)
        {
            return;
        }

        // The focused data device receives every selection change before the barrier replies. Its current offer
        // identifies the one source we must keep, even if some submissions were silently ignored.
        KeepSelectedClipboardSource(_selection?.SelectionMarker);
    }

    private void KeepSelectedClipboardSource(string? marker)
    {
        var failures = default(CleanupFailures);
        for (int index = _clipboardSources.Count - 1; index >= 0; index--)
        {
            var source = _clipboardSources[index];
            if (!string.Equals(source.SelectionMarker, marker, StringComparison.Ordinal))
            {
                _clipboardSources.RemoveAt(index);
                failures.Capture(source, static current => current.Dispose());
            }
        }

        failures.ThrowIfAny();
    }

    private void UpdateSelection(nint handle)
    {
        WaylandDataOffer? selected = null;
        if (handle != 0 && !_offers.TryGetValue(handle, out selected))
        {
            _selectionKnown = false;
            return;
        }

        Retire(_selection, selected);
        _selection = selected;
        _selectionKnown = true;
    }

    private void RemoveRetiredClipboardSources() => _clipboardSources.RemoveAll(static source => source.Finished);

    private void ReleaseClipboard(ref CleanupFailures failures)
    {
        failures.Capture(_clipboardSync, static callback => callback.Dispose());
        foreach (var source in _clipboardSources)
        {
            failures.Capture(source, static current => current.Dispose());
        }

        _clipboardSources.Clear();
        _selection = null;
        _selectionKnown = false;
    }
}
