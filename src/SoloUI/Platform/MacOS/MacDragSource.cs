using SoloUI.Input;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed class MacDragSource(MacSurface surface, DragData data, DragEffects allowed, InputOrigin origin)
{
    private bool _started;
    private nint _session;
    internal MacSurface Surface { get; } = surface;
    internal DragData Data { get; } = data;
    internal bool IsInternal => Data.Toolbox is not null;
    internal bool IsDone => Completion.Task.IsCompleted;
    internal TaskCompletionSource<Result<DragEffects, PlatformException>> Completion { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal void TryStart()
    {
        if (_started || IsDone) { return; }
        _started = true;
        nint nativeEvent = Surface.PressEvent(origin);
        if (nativeEvent == 0)
        {
            Completion.TrySetResult(new(new PlatformException("The AppKit drag's initiating press has ended.")));
            return;
        }
        Get(nativeEvent, Selector("retain"));
        try
        {
            var point = Point(nativeEvent, Selector("locationInWindow"));
            point = Point(Surface.View, Selector("convertPoint:fromView:"), point, 0);
            nint items = MacDragPasteboard.CreateItems(Data, point);
            if (items != 0)
            {
                _session = Get(Surface.View, Selector("beginDraggingSessionWithItems:event:source:"), items, nativeEvent, Surface.View);
            }
        }
        finally { Send(nativeEvent, Selector("release")); }
        if (_session == 0)
        {
            Completion.TrySetResult(new(new PlatformException("AppKit refused to start the drag session.")));
        }
    }

    internal nuint Operations(nint context) => IsInternal && context == 0 ? 0 : ToNative(allowed);

    internal void Finish(nint session, nuint effects)
    {
        if (!_started || (_session != 0 && session != _session)) { return; }
        Completion.TrySetResult(new(FromNative(effects) & allowed));
    }

    internal void Cancel() => Completion.TrySetResult(new(DragEffects.None));

    internal static nuint ToNative(DragEffects effects) =>
        (nuint)((effects.HasFlag(DragEffects.Copy) ? 1 : 0) | (effects.HasFlag(DragEffects.Link) ? 2 : 0)
            | (effects.HasFlag(DragEffects.Move) ? 16 : 0));

    internal static DragEffects FromNative(nuint effects) =>
        ((effects & 1) != 0 ? DragEffects.Copy : DragEffects.None)
        | ((effects & 2) != 0 ? DragEffects.Link : DragEffects.None)
        | ((effects & 16) != 0 ? DragEffects.Move : DragEffects.None);
}