using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI;

internal delegate void PaintCallback(in PaintContext context);

/// <summary>What a control paints with during one frame: the canvas, the damaged area, the theme and its visible state.</summary>
/// <remarks>
/// The canvas is already translated to the control and clipped to its damaged area. Paint every pixel inside the clip;
/// the damaged rectangle lets large content skip what lies outside it. The context is valid only during the paint call.
/// </remarks>
public readonly struct PaintContext
{
    internal PaintContext(Canvas canvas, RectangleF damage, Theme theme, VisualState state, Text.Font font)
    {
        Canvas = canvas;
        Damage = damage;
        Theme = canvas.ProjectedTheme ?? theme;
        State = state;
        Font = font;
    }

    /// <summary>Gets the canvas to draw on, in the control's local logical coordinates.</summary>
    public Canvas Canvas { get; }

    /// <summary>Gets the part of the control being repainted, in local logical coordinates.</summary>
    public RectangleF Damage { get; }

    /// <summary>Gets the effective theme of the control's window.</summary>
    public Theme Theme { get; }

    /// <summary>Gets the control's visible interaction state.</summary>
    public VisualState State { get; }

    /// <summary>
    /// Gets the same resolved font as <see cref="Control.Font"/>: the nearest explicit request, then type default,
    /// then theme font.
    /// </summary>
    public Text.Font Font { get; }

    /// <summary>Gets the colour to paint for <paramref name="role"/> in the control's visible state.</summary>
    /// <param name="role">A theme role or the control's own colour.</param>
    /// <returns>The state colour.</returns>
    public Color StateColor(Color role) => Theme.StateColor(role, State);

    /// <summary>Gets the text colour to paint for <paramref name="text"/> in the control's visible state.</summary>
    /// <param name="text">The base text colour.</param>
    /// <returns>The state text colour.</returns>
    public Color StateTextColor(Color text) => Theme.StateTextColor(text, State);
}
