using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using SoloUI.Platform.Linux;
using SoloUI.Input;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed class WaylandDataOffer : IWaylandEvents, IDisposable
{
    private readonly WaylandProxy _proxy;
    private readonly LinuxPipeTransfers _transfers;
    private string? _textMime;
    private readonly nint _handle;
    private uint _actions;
    private uint _selected;

    internal WaylandDataOffer(WaylandConnection connection, LinuxPipeTransfers transfers, nint handle)
    {
        _transfers = transfers;
        _handle = handle;
        _proxy = new(connection, this);
        _proxy.Bind(handle);
    }

    internal nint Handle => _handle;

    internal bool HasFiles { get; private set; }

    internal DragEffects Allowed => _proxy.Version >= 3 ? (DragEffects)(_actions & 3) : DragEffects.Copy;

    internal DragEffects Selected => _proxy.Version >= 3 ? _selected switch
    {
        1 => DragEffects.Copy,
        2 => DragEffects.Move,
        _ => DragEffects.None,
    } : DragEffects.Copy;

    internal Action? ActionsChanged { get; set; }

    internal bool HasToolboxMime { get; private set; }

    internal bool HasText => _textMime is not null;

    internal string? SelectionMarker { get; private set; }

    internal async ValueTask<Result<string, ClipboardUnavailableException>> ReadTextAsync(CancellationToken cancellationToken)
    {
        if (_textMime is null)
        {
            return new(string.Empty);
        }

        var started = StartRead(_textMime);
        if (!started.IsSuccess)
        {
            return new(started.Error);
        }

        // The UI-context continuation closes the actual read on cancellation. Replacing the offer leaves it running.
        using var transfer = started.Value;
        return cancellationToken.CanBeCanceled ? await transfer.Completion.AsTask().WaitAsync(cancellationToken)
            : await transfer.Completion;
    }

    internal Result<LinuxPipeTransfer, ClipboardUnavailableException> StartReadDrop()
    {
        string? mime = HasFiles ? "text/uri-list" : _textMime;
        return mime is not null ? StartRead(mime)
            : new(new ClipboardUnavailableException("The drag offers no supported data format."));
    }

    private Result<LinuxPipeTransfer, ClipboardUnavailableException> StartRead(string mimeType)
    {
        var created = _transfers.CreateRead();
        if (!created.IsSuccess)
        {
            return new(created.Error);
        }

        var (transfer, writer) = created.Value;
        bool sent = false;
        try
        {
            RequestReceive(Encoding.UTF8.GetBytes(mimeType + '\0'), writer);
            sent = true;

            return new(transfer);
        }
        finally
        {
            // libwayland copies the outgoing FD at marshal time. The source
            // must retain a blocking writer; only our read end is nonblocking.
            _ = LinuxPollNative.Close(writer);
            if (!sent)
            {
                transfer.Dispose();
            }
        }
    }

    internal unsafe void RequestReceive(ReadOnlySpan<byte> mime, int writer)
    {
        fixed (byte* text = mime)
        {
            Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
            arguments[0].Pointer = (nint)text;
            arguments[1].Signed = writer;
            _proxy.Send((uint)WlDataOfferRequest.Receive, arguments);
        }
    }

    internal unsafe DragEffects Accept(uint serial, DragEffects requested, bool toolbox = false)
    {
        var supported = requested & Allowed;
        var effect = (supported & DragEffects.Copy) != 0 ? DragEffects.Copy
            : (supported & DragEffects.Move) != 0 ? DragEffects.Move : DragEffects.None;
        string? mime = effect == DragEffects.None ? null
            : toolbox ? HasToolboxMime ? WaylandToolboxSource.Mime : null : HasFiles ? "text/uri-list" : _textMime;
        if (mime is null)
        {
            effect = DragEffects.None;
        }

        ReadOnlySpan<byte> encoded = mime switch
        {
            "text/uri-list" => "text/uri-list\0"u8,
            "text/plain;charset=utf-8" => "text/plain;charset=utf-8\0"u8,
            "text/plain" => "text/plain\0"u8,
            "UTF8_STRING" => "UTF8_STRING\0"u8,
            WaylandToolboxSource.Mime => WaylandToolboxSource.EncodedMime,
            _ => [],
        };
        fixed (byte* text = encoded)
        {
            Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
            arguments[0].Unsigned = serial;
            arguments[1].Pointer = (nint)text;
            _proxy.Send((uint)WlDataOfferRequest.Accept, arguments);
        }

        if (_proxy.Version >= 3)
        {
            Span<WaylandArgument> actions = stackalloc WaylandArgument[2];
            actions[0].Unsigned = (uint)effect;
            actions[1].Unsigned = (uint)effect;
            _proxy.Send((uint)WlDataOfferRequest.SetActions, actions);
        }

        return effect;
    }

    internal void Finish()
    {
        if (_proxy.Version >= 3)
        {
            _proxy.Send((uint)WlDataOfferRequest.Finish, []);
        }
    }

    public unsafe void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        if (opcode == (uint)WlDataOfferEvent.SourceActions)
        {
            _actions = arguments[0].Unsigned;
            ActionsChanged?.Invoke();
            return;
        }

        if (opcode == (uint)WlDataOfferEvent.Action)
        {
            uint selected = arguments[0].Unsigned;
            if (_selected != selected)
            {
                _selected = selected;
                ActionsChanged?.Invoke();
            }

            return;
        }

        if (opcode != (uint)WlDataOfferEvent.Offer)
        {
            return;
        }

        string? mime = Marshal.PtrToStringUTF8(arguments[0].Pointer);
        if (mime?.StartsWith(WaylandDataDevice.ClipboardMarkerPrefix, StringComparison.Ordinal) == true)
        {
            SelectionMarker = mime;
        }

        if (mime == WaylandToolboxSource.Mime) { HasToolboxMime = true; }

        if (mime == "text/uri-list")
        {
            HasFiles = true;
        }

        if (mime == "text/plain;charset=utf-8" || (_textMime != "text/plain;charset=utf-8"
            && (mime == "text/plain" || (mime == "UTF8_STRING" && _textMime is null))))
        {
            _textMime = mime;
        }
    }

    public void Dispose()
    {
        ActionsChanged = null;
        _proxy.Destroy((uint)WlDataOfferRequest.Destroy);
        _proxy.Dispose();
    }
}
