using System.Buffers.Binary;

namespace SoloUI.Platform.X11;

internal sealed unsafe partial class X11Ime
{
    private void RequestStyles()
    {
        RetireInput();
        _style = 0;
        ArmRequest();
        fixed (byte* name = "queryInputStyle\0"u8)
        {
            if (X11ImeNative.GetStyleValues(_client, (nint)(delegate* unmanaged[Cdecl]<nint, X11ImeValueReply*, nint, void>)&OnStyles,
                Data, name, 0) == 0)
            {
                _faulted = true;
            }
        }
    }

    private void ApplyStyles(X11ImeValueReply* reply)
    {
        CompleteRequest();
        if (reply == null || reply->Returned.Count != 1 || reply->Returned.Items == 0) { return; }
        var attr = (X11ImeAttribute*)reply->Returned.Items;
        if (attr->Value == 0 || attr->Length < 4) { return; }
        var bytes = new ReadOnlySpan<byte>((void*)attr->Value, attr->Length);
        ushort count = BinaryPrimitives.ReadUInt16LittleEndian(bytes);
        if (count > (bytes.Length - 4) / 4) { return; }
        Span<uint> styles = count <= 64 ? stackalloc uint[count] : new uint[count];
        for (int index = 0; index < count; index++)
        {
            styles[index] = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(4 + index * 4)..]);
        }
        _style = X11ImeProtocol.SelectStyle(styles);
    }

    private void StartContext(X11Surface surface)
    {
        uint style = _style;
        uint client = surface.Window;
        uint focus = client;
        nint callback = (nint)(delegate* unmanaged[Cdecl]<nint, ushort, nint, void>)&OnContext;
        _pending = new(surface, new(surface.Window, _generation, surface.TextInput.Revision));
        ArmRequest();
        bool accepted;
        fixed (byte* styleName = "inputStyle\0"u8)
        fixed (byte* clientName = "clientWindow\0"u8)
        fixed (byte* focusName = "focusWindow\0"u8)
        {
            if ((_style & X11ImeProtocol.PreeditPosition) != 0)
            {
                var spot = Spot(surface);
                var nested = MakeSpot(spot);
                try
                {
                    fixed (byte* preedit = "preeditAttributes\0"u8)
                    {
                        accepted = nested.Data != 0 && X11ImeNative.CreatePositionContext(_client, callback, Data,
                            styleName, &style, clientName, &client, focusName, &focus, preedit, &nested, 0) != 0;
                    }
                }
                finally { XcbNative.Free(nested.Data); }
            }
            else
            {
                accepted = X11ImeNative.CreateContext(_client, callback, Data, styleName, &style,
                    clientName, &client, focusName, &focus, 0) != 0;
            }
        }
        if (!accepted)
        {
            CompleteRequest();
            _pending = null;
            _failedGeneration = _generation;
        }
    }

    private void AcceptContext(ushort id)
    {
        CompleteRequest();
        var request = _pending;
        _pending = null;
        if (id == 0)
        {
            if (request is { } failed) { _failedGeneration = failed.Attempt.Generation; }
            return;
        }

        if (request is not { } created || !ReferenceEquals(created.Surface, _desired) || created.Surface.IsDisposed ||
            !created.Attempt.Matches(created.Surface.Window, _generation, created.Surface.TextInput.Revision) ||
            X11ImeNative.Focus(_client, id) == 0)
        {
            if (request is { } failed) { _failedGeneration = failed.Attempt.Generation; }
            RetireContext(id);
            return;
        }

        if (created.Surface.Events.OpenTextDelivery(created.Attempt.Revision) is not { } delivery)
        {
            _failedGeneration = _generation;
            RetireContext(id);
            return;
        }
        _context = new(id, created.Surface, _generation, delivery);
    }

    private void RetireContext(ushort id)
    {
        _keys.Retire();
        _ = X11ImeNative.Unfocus(_client, id);
        _retiring = id;
        ArmRequest();
        nint callback = (nint)(delegate* unmanaged[Cdecl]<nint, ushort, nint, void>)&OnContextRetired;
        if (X11ImeNative.DestroyContext(_client, id, callback, Data) == 0) { _faulted = true; }
    }

    private void UpdateSpot(ImeContext context)
    {
        if ((_style & X11ImeProtocol.PreeditPosition) == 0) { return; }
        var spot = Spot(context.Surface);
        if (context.Spot == spot) { return; }
        var nested = MakeSpot(spot);
        try
        {
            fixed (byte* preedit = "preeditAttributes\0"u8)
            {
                if (nested.Data != 0 && X11ImeNative.SetSpot(_client, context.Id, 0, 0, preedit, &nested, 0) != 0)
                {
                    context.Spot = spot;
                }
            }
        }
        finally { XcbNative.Free(nested.Data); }
    }

    private X11ImeNestedList MakeSpot(X11ImeSpot spot)
    {
        fixed (byte* name = "spotLocation\0"u8)
        {
            return X11ImeNative.SpotList(_client, name, &spot, 0);
        }
    }

    private static X11ImeSpot Spot(X11Surface surface) =>
        new(Coordinate(LayoutRounding.PhysicalEdge(surface.TextInput.CaretBounds.X, surface.Configuration.Scale)),
            Coordinate(LayoutRounding.PhysicalEdge(surface.TextInput.CaretBounds.Bottom, surface.Configuration.Scale)));
}
