using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Platform;

// An embedded surface can return unused movement to its enclosing document after routing through its own ancestors.
internal interface IScrollChain
{
    void FinishWheel(in WheelInput input, WheelEventArgs result);
    PointF ContinuePan(PointF remaining);
}
