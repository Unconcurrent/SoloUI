using System.Drawing;

namespace SoloUI;

public partial class Window
{
    private ToolTipPresenter? _toolTips;

    /// <summary>Lets a window present hints inside its own client area instead of opening a tooltip popup.</summary>
    /// <param name="hit">The hovered control, or null to dismiss transient content.</param>
    /// <param name="position">The latest pointer position in logical window coordinates.</param>
    /// <param name="pressed">The pressed button, or None for hover and dismissal.</param>
    /// <returns>True when the window handles presentation. The default uses the standard delayed popup.</returns>
    protected internal virtual bool OnToolTipInput(Control? hit, PointF position, Input.PointerButton pressed) => false;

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
