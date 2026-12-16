using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Input;

namespace SoloUI.Platform.Browser;

[SupportedOSPlatform("browser")]
internal sealed partial class BrowserPlatform : ILocalDragHost<BrowserSurface>
{
    private LocalDrag<BrowserSurface>? _textDrag;
    private long _lastTextDrag;

    internal Result<ValueTask<Result<DragEffects, PlatformException>>, PlatformException> StartTextDrag(
        BrowserSurface source, DragData data, DragEffects allowed, InputOrigin origin)
    {
        if (data.Toolbox is { } toolbox)
        {
            if (allowed != DragEffects.Copy || !toolbox.TryIssue(source, origin))
            {
                return new(new PlatformException("The Toolbox copy needs a current local placement request."));
            }
        }
        else if (data.Text is not { Length: > 0 } || (allowed & DragEffects.Copy) == 0)
        {
            return new(new PlatformException("The browser supports in-page plain-text Copy drags."));
        }
        if (_textDrag is not null || source.Disposed || !CanGrab(source, origin) || !BrowserInterop.BeginTextDrag(source.Id))
        {
            return new(new PlatformException("The browser drag needs a live pointer press and an idle surface."));
        }
        // The page runs queued input before a routing call returns, so a drop is settled where it is sent.
        var drag = new LocalDrag<BrowserSurface>(this, source, data, DragEffects.Copy, settlesDrop: true);
        _textDrag = drag;
        if (data.Toolbox?.Visual is { } visual) { SetDragImage(visual, source.Scale); }
        return new(drag.Completion);
    }

    private static unsafe void SetDragImage(ToolboxDragVisual visual, float scale)
    {
        var image = visual.Image;
        // Drag previews originate in public bitmaps and are uploaded once per drag.
        var rgba = new uint[image.Width * image.Height];
        var source = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(image.Pixels);
        for (int i = 0; i < rgba.Length; i++) { rgba[i] = Drawing.PixelOperations.BlendStraight(0, source[i]); }
        fixed (uint* address = rgba)
        {
            BrowserInterop.DragImage(image.Width, image.Height, (nint)address, visual.Hotspot.X, visual.Hotspot.Y, scale);
        }
    }

    internal void RouteTextDrag(int source, int targetId, PointF point, KeyModifiers modifiers, bool release)
    {
        if (_textDrag is { } drag && drag.Source.Id == source) { drag.Route(Find(targetId), point, modifiers, release); }
    }

    internal void AcceptTextDrag(BrowserSurface target, DragSessionId session, DragEffects effect) =>
        _textDrag?.Accept(target, session, effect);

    internal void CompleteTextDrop(BrowserSurface target, DragSessionId session, bool delivered) =>
        _textDrag?.CompleteDrop(target, session, delivered);

    internal void CancelTextDrag(int source)
    {
        if (_textDrag is { } drag && drag.Source.Id == source) { drag.Finish(DragEffects.None); }
    }

    private void RetireTextDrag(BrowserSurface surface) => _textDrag?.Retire(surface);

    DragSessionId ILocalDragHost<BrowserSurface>.NextDragSession() => new(++_lastTextDrag);

    bool ILocalDragHost<BrowserSurface>.ReceivesDrop(BrowserSurface surface) =>
        !surface.Disposed && surface.Events is not WindowHost { IsRouteSuspended: true };

    void ILocalDragHost<BrowserSurface>.DeliverDrag(BrowserSurface surface, in DragInput input)
    {
        if (!surface.Disposed) { Enqueue(new(EventKind.Drag, surface) { Drag = input }); }
    }

    void ILocalDragHost<BrowserSurface>.SettleDrag() => Pump();

    void ILocalDragHost<BrowserSurface>.ShowDragEffect(BrowserSurface source, DragEffects accepted) =>
        BrowserInterop.TextDragEffect(source.Id, accepted != DragEffects.None);

    void ILocalDragHost<BrowserSurface>.EndDrag(BrowserSurface source)
    {
        _textDrag = null;
        BrowserInterop.EndTextDrag(source.Id);
    }
}
