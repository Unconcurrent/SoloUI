using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using SoloUI.Input;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandDataSource : IWaylandEvents, IDisposable
{
    private readonly WaylandProxy _proxy;
    private readonly LinuxPipeTransfers _transfers;
    private readonly LinuxDataPayload _payload;
    private readonly DragEffects _allowed;
    internal WaylandToolboxSource? Toolbox { get; }

    internal WaylandToolboxIcon? ToolboxIcon { private get; set; }
    private readonly TaskCompletionSource<Result<DragEffects, PlatformException>> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<LinuxPipeTransfer> _writes = [];
    private WaylandDragCompletion _dragCompletion;

    private bool IsDrag => _allowed != DragEffects.None;

    private WaylandDataSource(WaylandConnection connection, LinuxPipeTransfers transfers,
        in LinuxDataPayload payload, DragEffects allowed, nint origin, string? selectionMarker, WaylandToolboxSource? toolbox)
    {
        _proxy = new(connection, this);
        _transfers = transfers;
        _payload = payload;
        _allowed = allowed;
        Origin = origin;
        SelectionMarker = selectionMarker;
        Toolbox = toolbox;
    }

    internal nint Handle => _proxy.Handle;

    internal nint Origin { get; }

    internal string? SelectionMarker { get; }

    internal bool Finished { get; private set; }

    internal ValueTask<Result<DragEffects, PlatformException>> Completion => new(_completion.Task);

    internal static Result<WaylandDataSource, ClipboardUnavailableException> Create(
        WaylandConnection connection, WaylandProxy manager, LinuxPipeTransfers transfers,
        in LinuxDataPayload payload, DragEffects allowed = DragEffects.None, nint origin = 0,
        string? selectionMarker = null, WaylandToolboxSource? toolbox = null)
    {
        var source = new WaylandDataSource(connection, transfers, payload, allowed, origin, selectionMarker, toolbox);
        bool transferred = false;
        try
        {
            WaylandArgument argument = default;
            nint handle = manager.Create((uint)WlDataDeviceManagerRequest.CreateDataSource,
                connection.Protocols.WlDataSource, new ReadOnlySpan<WaylandArgument>(&argument, 1), manager.Version);
            if (handle == 0)
            {
                return new(new ClipboardUnavailableException("Wayland could not create a data source."));
            }

            source._proxy.Bind(handle);
            if (toolbox is not null)
            {
                source.Offer(WaylandToolboxSource.EncodedMime);
            }
            else if (payload.Files)
            {
                source.Offer("text/uri-list\0"u8);
            }
            else
            {
                source.Offer("text/plain;charset=utf-8\0"u8);
                source.Offer("text/plain\0"u8);
                source.Offer("UTF8_STRING\0"u8);
            }

            if (allowed != DragEffects.None)
            {
                argument.Unsigned = (uint)(allowed & (DragEffects.Copy | DragEffects.Move));
                source._proxy.Send((uint)WlDataSourceRequest.SetActions, new ReadOnlySpan<WaylandArgument>(&argument, 1));
            }

            if (selectionMarker is not null)
            {
                source.Offer(Encoding.UTF8.GetBytes(selectionMarker + '\0'));
            }

            transferred = true;
            return new(source);
        }
        finally
        {
            if (!transferred)
            {
                source.Dispose();
            }
        }
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        switch ((WlDataSourceEvent)opcode)
        {
            case WlDataSourceEvent.Send:
                Send(arguments[0].Pointer, arguments[1].Signed);
                break;
            case WlDataSourceEvent.Action:
                _dragCompletion.SelectAction(arguments[0].Unsigned, _allowed);
                break;
            case WlDataSourceEvent.DndDropPerformed:
                _dragCompletion.DropPerformed();
                break;
            case WlDataSourceEvent.DndFinished:
                _dragCompletion.Finish();
                break;
            case WlDataSourceEvent.Cancelled:
                Finish(DragEffects.None);
                break;
        }
    }

    private void Send(nint mimePointer, int descriptor)
    {
        bool transferred = false;
        try
        {
            string? mime = Marshal.PtrToStringUTF8(mimePointer);
            if (Toolbox is { } toolbox)
            {
                if (!Finished && mime == WaylandToolboxSource.Mime) { toolbox.Receive(this, descriptor); }
                return;
            }

            if (SelectionMarker is { } marker && string.Equals(mime, marker, StringComparison.Ordinal))
            {
                // The marker is an identity only. Closing the descriptor sends its empty payload.
                return;
            }

            if (!Finished && _payload.Supports(mime))
            {
                transferred = true;
                var written = _transfers.Write(descriptor, _payload.Bytes);
                if (IsDrag)
                {
                    TrackDragWrite(written);
                }

                // A clipboard reader owns this transfer once accepted. The poll holds its bytes and descriptor even
                // if the selection source is replaced or one of the other readers disconnects.
            }
            else if (!Finished && IsDrag)
            {
                Finish(DragEffects.None);
            }
        }
        finally
        {
            if (!transferred)
            {
                _ = LinuxPollNative.Close(descriptor);
            }
        }
    }

    private void TrackDragWrite(Result<LinuxPipeTransfer?, ClipboardUnavailableException> written)
    {
        if (!written.IsSuccess)
        {
            Finish(DragEffects.None);
        }
        else if (written.Value is { } pending)
        {
            _writes.Add(pending);
        }
    }

    internal void Pump()
    {
        if (Finished)
        {
            return;
        }

        if (Toolbox is { } toolbox) { ToolboxIcon?.SetVisible(!toolbox.Receipt.ShowsProjection); }

        for (int index = 0; index < _writes.Count;)
        {
            var pending = _writes[index].Completion;
            if (pending.IsCompletedSuccessfully)
            {
                var result = pending.Result;
                _writes[index].Dispose();
                _writes.RemoveAt(index);
                if (!result.IsSuccess)
                {
                    Finish(DragEffects.None);
                    return;
                }
            }
            else
            {
                index++;
            }
        }

        if (_dragCompletion.GetFinishedEffect(_writes.Count) is { } effect)
        {
            Finish(effect);
        }
    }

    private void Offer(ReadOnlySpan<byte> name)
    {
        fixed (byte* text = name)
        {
            WaylandArgument argument = default;
            argument.Pointer = (nint)text;
            _proxy.Send((uint)WlDataSourceRequest.Offer, new ReadOnlySpan<WaylandArgument>(&argument, 1));
        }
    }

    private void Finish(DragEffects effect)
    {
        if (!Finished)
        {
            Finished = true;
            if (Toolbox is { } toolbox && !toolbox.Receipt.WasPlaced) { effect = DragEffects.None; }
            _completion.SetResult(new(effect));
            var failures = default(CleanupFailures);
            foreach (var pending in _writes)
            {
                failures.Capture(pending, static transfer => transfer.Dispose());
            }

            _writes.Clear();
            failures.Capture(_proxy, static proxy => proxy.Destroy((uint)WlDataSourceRequest.Destroy));
            failures.Capture(_proxy, static proxy => proxy.Dispose());
            if (ToolboxIcon is { } icon)
            {
                ToolboxIcon = null;
                failures.Capture(icon, static visual => visual.Dispose());
            }
            failures.ThrowIfAny();
        }
    }

    public void Dispose() => Finish(DragEffects.None);
}
