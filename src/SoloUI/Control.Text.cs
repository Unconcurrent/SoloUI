using System.Drawing;
using SoloUI.Text;
using Font = SoloUI.Text.Font;

namespace SoloUI;

public abstract partial class Control
{
    /// <summary>Measures unwrapped text with the control's effective font.</summary>
    /// <param name="text">The text to measure.</param>
    /// <param name="available">Nonnegative logical available dimensions; positive infinity is allowed.</param>
    /// <returns>The logical width and complete line height extent.</returns>
    protected SizeF MeasureText(string text, SizeF available) => MeasureText(text, available, TextWrapping.NoWrap);

    /// <summary>Measures text with the control's effective font and the same cache used during painting.</summary>
    /// <param name="text">The text to measure.</param>
    /// <param name="available">Nonnegative logical available dimensions; positive infinity is allowed.</param>
    /// <param name="wrapping">Whether to wrap at the available width.</param>
    /// <returns>The logical width and complete line height extent.</returns>
    /// <exception cref="ObjectDisposedException">The control is disposed or being disposed.</exception>
    /// <exception cref="InvalidOperationException">There is no live text surface, or the caller is not on its UI thread.</exception>
    protected SizeF MeasureText(string text, SizeF available, TextWrapping wrapping)
    {
        TextRenderer renderer = MeasureTextContext;
        Font font = Font;
        return renderer.Measure(text, font, available, wrapping);
    }

    /// <summary>Measures unwrapped text with a font request and the window's proportional theme metrics.</summary>
    /// <param name="text">The text to measure.</param>
    /// <param name="font">The font request, including its logical pixel size.</param>
    /// <param name="available">Nonnegative logical available dimensions; positive infinity is allowed.</param>
    /// <returns>The logical width and complete line height extent.</returns>
    protected SizeF MeasureText(string text, Font font, SizeF available) => MeasureText(text, font, available, TextWrapping.NoWrap);

    /// <summary>Measures a font request with the window's proportional theme metrics and shared text cache.</summary>
    /// <param name="text">The text to measure.</param>
    /// <param name="font">The font request, including its logical pixel size.</param>
    /// <param name="available">Nonnegative logical available dimensions; positive infinity is allowed.</param>
    /// <param name="wrapping">Whether to wrap at the available width.</param>
    /// <returns>The logical width and complete line height extent.</returns>
    /// <exception cref="ObjectDisposedException">The control is disposed or being disposed.</exception>
    /// <exception cref="InvalidOperationException">There is no live text surface, or the caller is not on its UI thread.</exception>
    protected SizeF MeasureText(string text, Font font, SizeF available, TextWrapping wrapping)
        => MeasureTextContext.Measure(text, font, available, wrapping);

    private TextRenderer MeasureTextContext
    {
        get
        {
            ThrowIfTerminal();
            SurfaceRoot surface = Surface ?? throw new InvalidOperationException("Text measurement requires an attached control.");
            WindowHost host = surface.Host ?? throw new InvalidOperationException("Text measurement requires a live window surface.");
            if (!host.Application.Dispatcher.CheckAccess())
            {
                throw new InvalidOperationException("Measure text on the owning application's UI thread.");
            }

            return surface.TextRenderer ?? throw new InvalidOperationException("Text measurement requires a live window surface.");
        }
    }
}
