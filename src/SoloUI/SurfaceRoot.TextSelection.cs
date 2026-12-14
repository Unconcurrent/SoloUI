using SoloUI.Text;

namespace SoloUI;

internal sealed partial class SurfaceRoot
{
    internal SurfaceTextSelection TextSelection { get; }

    internal TextSelectionRange? ReadTextSelection()
    {
        Root.VerifyOwnerThread();
        return TextSelection.Snapshot;
    }

    internal string ReadSelectedText()
    {
        Root.VerifyOwnerThread();
        return TextSelection.GetSelectedText();
    }
}
