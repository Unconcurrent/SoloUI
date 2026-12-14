using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Input;

namespace SoloUI.Platform.Browser;

[SupportedOSPlatform("browser")]
internal sealed partial class BrowserPlatform
{
    private static readonly DragData _textOffer = DragData.Announced(hasText: true, hasFiles: false);
    private TextDrag? _textDrag;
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
        var drag = new TextDrag(source, data);
        _textDrag = drag;
        if (data.Toolbox?.Visual is { } visual) { SetDragImage(visual, source.Scale); }
        return new(new ValueTask<Result<DragEffects, PlatformException>>(drag.Completion.Task));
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
        if (_textDrag is not { } drag || drag.Source.Id != source || drag.Drop is not null) { return; }
        var target = Find(targetId);
        if (target != drag.Target)
        {
            LeaveTextDrag(drag);
            if (target is not null)
            {
                drag.Target = target;
                drag.Session = new(++_lastTextDrag);
                QueueTextHover(drag, DragInputKind.Enter, point, modifiers);
            }
        }
        else if (target is not null && (drag.Position != point || drag.Modifiers != modifiers))
        {
            QueueTextHover(drag, DragInputKind.Over, point, modifiers);
        }
        Pump();
        if (!release || _textDrag != drag) { return; }
        if (drag.Target is not { Disposed: false } recipient || !drag.Accepted ||
            recipient.Events is WindowHost { IsRouteSuspended: true })
        {
            FinishTextDrag(drag, DragEffects.None);
            return;
        }

        var arrival = new SynchronousDrop();
        drag.Drop = arrival;
        Enqueue(new(EventKind.Drag, recipient)
        {
            Drag = new(drag.Session, DragInputKind.Drop, point, drag.Data, DragEffects.Copy, modifiers, DragEffects.Copy,
                Arrival: arrival),
        });
        try { Pump(); }
        finally
        {
            bool delivered = arrival.Close();
            if (_textDrag == drag) { FinishTextDrag(drag, delivered ? DragEffects.Copy : DragEffects.None); }
        }
    }

    private void QueueTextHover(TextDrag drag, DragInputKind kind, PointF point, KeyModifiers modifiers)
    {
        drag.Position = point;
        drag.Modifiers = modifiers;
        drag.Accepted = false;
        Enqueue(new(EventKind.Drag, drag.Target)
        {
            Drag = new(drag.Session, kind, point, drag.Offer, DragEffects.Copy, modifiers, DragEffects.None),
        });
    }

    internal void AcceptTextDrag(BrowserSurface target, DragSessionId session, DragEffects effect)
    {
        if (_textDrag is { Drop: null } drag && drag.Target == target && drag.Session == session)
        {
            drag.Accepted = effect == DragEffects.Copy;
            BrowserInterop.TextDragEffect(drag.Source.Id, drag.Accepted);
        }
    }

    internal void CompleteTextDrop(BrowserSurface target, DragSessionId session, bool delivered)
    {
        if (_textDrag is { Drop: not null } drag && drag.Target == target && drag.Session == session)
        {
            FinishTextDrag(drag, delivered ? DragEffects.Copy : DragEffects.None);
        }
    }

    internal void CancelTextDrag(int source)
    {
        if (_textDrag is { } drag && drag.Source.Id == source) { FinishTextDrag(drag, DragEffects.None); }
    }

    private void RetireTextDrag(BrowserSurface surface)
    {
        if (_textDrag is { } drag && (drag.Source == surface || drag.Target == surface))
        {
            FinishTextDrag(drag, DragEffects.None);
        }
    }

    private void FinishTextDrag(TextDrag drag, DragEffects effect)
    {
        _textDrag = null;
        if (effect == DragEffects.None)
        {
            drag.Drop?.Refuse();
            LeaveTextDrag(drag);
        }
        BrowserInterop.EndTextDrag(drag.Source.Id);
        drag.Completion.SetResult(new(effect));
    }

    private void LeaveTextDrag(TextDrag drag)
    {
        if (drag.Target is { Disposed: false } target)
        {
            Enqueue(new(EventKind.Drag, target)
            {
                Drag = new(drag.Session, DragInputKind.Leave, drag.Position, drag.Offer, DragEffects.Copy,
                    drag.Modifiers, DragEffects.None),
            });
        }
        drag.Target = null;
        drag.Accepted = false;
        BrowserInterop.TextDragEffect(drag.Source.Id, false);
    }

    private sealed class TextDrag(BrowserSurface source, DragData data)
    {
        internal BrowserSurface Source { get; } = source;
        internal DragData Data { get; } = data;
        internal DragData Offer => Data.Toolbox is null ? _textOffer : Data;
        internal readonly TaskCompletionSource<Result<DragEffects, PlatformException>> Completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal BrowserSurface? Target;
        internal DragSessionId Session;
        internal PointF Position;
        internal KeyModifiers Modifiers;
        internal SynchronousDrop? Drop;
        internal bool Accepted;
    }
}
