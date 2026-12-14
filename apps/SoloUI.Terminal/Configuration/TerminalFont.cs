using SoloUI.Controls.Terminal;
using SoloUI.Text;

namespace SoloUI.Terminal.Configuration;

internal static class TerminalFont
{
    internal const string PreviewText = "Aa 0123  $ echo hello";
    internal const string SelectionPreviewText = "Selected text";

    internal static string ResolveFamily(FontCatalogue fonts, string requested, float size) =>
        fonts.CanRenderFamily(new Font(requested, size), PreviewText + " " + SelectionPreviewText)
            ? requested : TerminalAppearance.Default.FontFamily;
}
