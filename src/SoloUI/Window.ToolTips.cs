using System.Drawing;

namespace SoloUI;

public partial class Window
{
    private ToolTipPresenter? _toolTips;

    internal void ToolTipPointer(Control? hit, PointF point)
    {
        Control? candidate = hit;
        while (candidate is not null && !candidate.HasToolTip) { candidate = candidate.Parent; }
        if (hit is null || candidate is null) { _toolTips?.HideCapturing().ThrowIfAny(); return; }
        (_toolTips ??= new(this)).Pointer(hit, candidate, point);
    }

    internal void ToolTipForDesignGrip(string text, PointF point) =>
        (_toolTips ??= new(this)).Pointer(this, this, point, text);

    internal void HideToolTip() => HideToolTipCapturing().ThrowIfAny();

    internal CleanupFailures HideToolTipCapturing() => _toolTips?.HideCapturing() ?? default;

    internal CleanupFailures HideToolTipFor(Control owner) => _toolTips?.HideFor(owner) ?? default;

    internal void ToolTipContentChanged(Control owner) => _toolTips?.ContentChanged(owner);

    internal CleanupFailures ReleaseToolTipPresenter()
    {
        ToolTipPresenter? presenter = _toolTips;
        _toolTips = null;
        return presenter?.Release() ?? default;
    }
}
