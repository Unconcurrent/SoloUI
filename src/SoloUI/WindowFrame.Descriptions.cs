using SoloUI.Drawing;

namespace SoloUI;

internal sealed partial class WindowFrame
{
    private DescriptionPaintCapture? _descriptionCapture;

    private void PrepareDescriptionObservation(Canvas canvas, DamageRegion damage)
    {
        if (_host.Application.DescriptionObserver is not { } observation)
        {
            return;
        }
        _descriptionCapture ??= new(observation);
        _descriptionCapture.BeginFrame(damage);
        canvas.DescriptionObservation = _descriptionCapture;
    }

    internal void RetireDescriptionObservation()
    {
        if (_canvas is { } canvas) { canvas.DescriptionObservation = null; }
        _descriptionCapture?.FinishFrame(commit: false);
        _descriptionCapture = null;
    }

    private void FinishDescriptionObservation(SurfaceRoot window, bool committed)
    {
        if (_descriptionCapture is not { } capture) { return; }
        capture.FinishFrame(committed);
        if (committed) { _host.Application.NotifyDescriptionChanged(window.Root); }
    }
}
