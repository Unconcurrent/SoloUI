using System.Runtime.InteropServices.Marshalling;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Platform.Windows;

internal abstract unsafe partial class WindowsSurface
{
    private WindowsOleTarget? _dropTarget;

    public bool SupportsLocalDesignerDrag => true;
    public bool SupportsRenderedDesignerDrag => true;
    public bool SupportsLocalTextRotation => true;
    internal WindowsTextDrag? ActiveTextDrag { get; set; }

    internal PlatformException? RegisterDragTarget()
    {
        var target = new WindowsOleTarget(this, Platform, Events);
        var native = ComInterfaceMarshaller<IOleDropTarget>.ConvertToUnmanaged(target);
        try
        {
            var hr = WindowsOle.RegisterDragDrop(Handle, (nint)native);
            if (hr < 0)
            {
                return new PlatformException($"RegisterDragDrop failed (HRESULT 0x{hr:X8}).");
            }

            _dropTarget = target;
            return null;
        }
        finally
        {
            ComInterfaceMarshaller<IOleDropTarget>.Free(native);
        }
    }

    private void DisposeDragTarget()
    {
        Platform.RetireTouchDrag(this);
        if (_dropTarget is not null)
        {
            _dropTarget = null;
            _ = WindowsOle.RevokeDragDrop(Handle);
        }
    }

    public Result<ValueTask<Result<DragEffects, PlatformException>>, PlatformException> StartDrag(
        DragData data, DragEffects allowedEffects, InputOrigin origin)
    {
        var button = ClaimPointerHandoff(origin);
        if (button == PointerButton.None) { return StartTouchDrag(data, allowedEffects, origin); }

        var operation = new WindowsDragOperation(Platform, this, data, allowedEffects, origin, button);
        Platform.Enqueue(operation);
        return new(operation.Completion);
    }

    public void AcceptDrag(DragSessionId session, DragEffects effect) => AcceptDrag(session, effect, null);

    public void AcceptDrag(DragSessionId session, DragEffects effect, LocalTextRotation? rotation)
    {
        _dropTarget?.Accept(session, effect, rotation);
        Platform.AcceptTouchDrag(this, session, effect);
    }

    // OLE settles the system transfer in IDropTarget.Drop. A drag carried by a finger ends with this report.
    public void CompleteDrop(DragSessionId session, bool accept) => Platform.CompleteTouchDrop(this, session, accept);
}
