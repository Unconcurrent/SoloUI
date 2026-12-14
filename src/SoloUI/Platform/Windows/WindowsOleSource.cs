using System.Runtime.InteropServices.Marshalling;
using SoloUI.Input;

namespace SoloUI.Platform.Windows;

[GeneratedComClass]
internal sealed partial class WindowsOleSource(WindowsPlatform platform, WindowsSurface surface, PointerButton button) : IOleDropSource
{
    internal bool Cancelled { get; set; }
    internal WindowsToolboxFeedback? Feedback { get; set; }

    public int QueryContinueDrag(int escape, uint state)
    {
        try
        {
            platform.PumpOlePass();
            if (escape != 0 || Cancelled || surface.Handle == 0 || Feedback is { Retired: true }) { return WindowsOle.Cancel; }
            if (!WindowsPlatform.IsButtonHeld(button)) { return WindowsOle.Drop; }
            return Feedback?.PaintPosition() == false ? WindowsOle.Cancel : 0;
        }
        catch (Exception error)
        {
            platform.RecordCallbackFailure(error);
            return WindowsOle.Cancel;
        }
    }

    public int GiveFeedback(uint effect)
    {
        if (Feedback is not { } feedback) { return WindowsOle.DefaultCursors; }
        feedback.ShowHand(surface.Scale);
        return 0;
    }
}

internal sealed unsafe class WindowsDragOperation(
    WindowsPlatform platform, WindowsSurface source, DragData data, DragEffects allowed, InputOrigin origin, PointerButton button)
    : WindowsPlatform.NativeOperation
{
    private readonly TaskCompletionSource<Result<DragEffects, PlatformException>> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private WindowsOleSource? _source;

    internal override WindowsSurface Owner => source;
    internal override bool RequiresLivePress => true;
    internal ValueTask<Result<DragEffects, PlatformException>> Completion => new(_completion.Task);

    internal override void Run()
    {
        _source = new WindowsOleSource(platform, source, button);
        var nativeSource = ComInterfaceMarshaller<IOleDropSource>.ConvertToUnmanaged(_source);
        void* nativeData = null;
        try
        {
            nativeData = ComInterfaceMarshaller<IOleDataObject>.ConvertToUnmanaged(new WindowsOleData(data));
            if (!source.IssuePointerHandoff(origin) || _source.Cancelled)
            {
                CancelPending();
                return;
            }

            if (data.Toolbox is { } toolbox && !toolbox.TryIssue(source, origin))
            {
                CancelPending();
                return;
            }

            using var visual = data.Toolbox is { Visual: { } specimen } receipt
                ? new WindowsToolboxFeedback(source, receipt, specimen)
                : null;
            if (visual is { IsReady: false })
            {
                _completion.TrySetResult(new(new PlatformException("The Win32 component drag image could not be shown.")));
                return;
            }
            _source.Feedback = visual;
            using var local = platform.TrackToolboxObject((nint)nativeData, data);
            if (data.TextMove is { } textMove)
            {
                source.ActiveTextDrag = new(source, (nint)nativeData, textMove);
                textMove.Activate();
            }
            var hr = WindowsOle.DoDragDrop((nint)nativeData, (nint)nativeSource, (uint)allowed, out var effect);
            _completion.SetResult(DecodeOutcome(hr, effect, allowed));
        }
        finally
        {
            source.ActiveTextDrag = null;
            data.TextMove?.Retire();
            data.Toolbox?.Retire();
            ComInterfaceMarshaller<IOleDataObject>.Free(nativeData);
            ComInterfaceMarshaller<IOleDropSource>.Free(nativeSource);
            _source = null;
        }
    }

    internal static Result<DragEffects, PlatformException> DecodeOutcome(int hr, uint effect, DragEffects allowed) => hr switch
    {
        WindowsOle.Drop => new((DragEffects)effect & allowed),
        WindowsOle.Cancel => new(DragEffects.None),
        _ => new(new PlatformException($"DoDragDrop failed (HRESULT 0x{hr:X8}).")),
    };

    internal override void CancelPending()
    {
        data.Toolbox?.Retire();
        source.CancelPointerHandoff(origin);
        _completion.TrySetResult(new(new PlatformException("The drag gesture ended before Windows started the drag.")));
    }

    internal override void CancelActive()
    {
        source.ActiveTextDrag = null;
        data.TextMove?.Retire();
        data.Toolbox?.Retire();
        if (_source is { } active)
        {
            active.Cancelled = true;
        }
    }
}
