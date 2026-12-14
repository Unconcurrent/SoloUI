using System.Drawing;
using SoloUI.Inspection;

namespace SoloUI.Platform.Browser;

internal abstract partial class BrowserSurface : IInspectorSurface
{
    IReadOnlyList<Rectangle>? IInspectorSurface.InspectorDamage => null;
    InspectorBounds? IInspectorSurface.InspectorPageBounds
    {
        get
        {
            var values = BrowserInterop.InspectorBounds(Id);
            return new((float)values[0], (float)values[1], (float)values[2], (float)values[3]);
        }
    }
}
