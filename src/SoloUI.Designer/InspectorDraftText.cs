using SoloUI.Controls;

namespace SoloUI.Designer;

internal static class InspectorDraftText
{
    // Only write the canonical presentation when the owner needs to replace
    // the draft. Reassigning an equivalent number can erase a decimal point,
    // leading zero, or selection that the author is still using.
    internal static string Accept(TextField field, string canonical, bool keepDraft)
    {
        if (!keepDraft) { field.Text = canonical; }
        return field.Text;
    }
}
