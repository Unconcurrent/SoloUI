namespace SoloUI.Text;

public sealed partial class TextLayout
{
    /// <summary>Creates an immutable logical snapshot, sharing the running application's font and shaping caches.</summary>
    /// <remarks>Call on the application's UI thread. A matching cached snapshot may be returned; retained snapshots never change.</remarks>
    /// <param name="text">The complete source text, including text hidden by layout limits.</param>
    /// <param name="font">The font request, resolved through the application's fallback chain.</param>
    /// <param name="options">Logical limits and alignment; the default uses natural font metrics and no wrapping.</param>
    /// <returns>A scale-independent snapshot that owns its storage.</returns>
    /// <exception cref="ArgumentNullException">The text or font is null.</exception>
    /// <exception cref="InvalidOperationException">There is no running application on the caller's thread.</exception>
    public static TextLayout Create(string text, Font font, TextLayoutOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(font);
        if (Application.Current is not { } app || !app.Dispatcher.CheckAccess())
        {
            throw new InvalidOperationException("Create text layouts on the UI thread of a running application.");
        }

        return app.TextLayouts.CreateSnapshot(text, font, options);
    }
}
