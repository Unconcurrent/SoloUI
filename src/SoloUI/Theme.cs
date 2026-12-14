using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Platform;
using SoloUI.Text;

namespace SoloUI;

/// <summary>
/// The colours and metrics a window's controls paint and measure with, following the shadcn/ui colour roles.
/// </summary>
/// <remarks>
/// <para>
/// A theme is immutable. A variant is derived from an existing theme with a <see langword="with"/> expression, for
/// example <c>Theme.Black with { Primary = Color.FromArgb(0x8A, 0x2B, 0xE2) }</c>.
/// </para>
/// <para>
/// <see cref="Default"/> uses the provider's light or dark theme according to the system preference,
/// with <see cref="Accent"/> following the system accent colour, and changes when
/// the system setting changes. A theme derived from <see cref="Default"/> with <see langword="with"/> is an ordinary
/// fixed theme with the White colours and the changes made.
/// </para>
/// </remarks>
public sealed record Theme
{
    /// <summary>Gets the light theme.</summary>
    public static Theme White => ShippedThemes.White;

    /// <summary>Gets the dark theme.</summary>
    public static Theme Black => ShippedThemes.Black;

    /// <summary>Gets the theme that follows the system light/dark preference and accent colour.</summary>
    public static Theme Default => ShippedThemes.Default;

    internal Color WindowSurface { get; init; }

    /// <summary>Gets the colour of the window background and the default surface.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color Background
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of default text and icons on <see cref="Background"/>.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color Foreground
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of grouped surfaces such as group boxes and side panels.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color Card
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of text on <see cref="Card"/>.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color CardForeground
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of menus, dropdown lists and tooltips.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color Popover
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of text on <see cref="Popover"/>.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color PopoverForeground
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of main actions, such as the default button, and the hovered menu item.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color Primary
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of text on <see cref="Primary"/>.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color PrimaryForeground
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of secondary actions, such as ordinary buttons.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color Secondary
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of text on <see cref="Secondary"/>.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color SecondaryForeground
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of subdued surfaces, such as headers and inactive tabs.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color Muted
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of subdued text, such as placeholders and section headers.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color MutedForeground
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of highlights; under <see cref="Default"/> it follows the system accent colour.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color Accent
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of text on <see cref="Accent"/>.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color AccentForeground
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of dangerous actions and error states.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color Destructive
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of text on <see cref="Destructive"/>.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color DestructiveForeground
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of warnings, such as a message dialog's warning icon.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color Warning
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of text and signs on <see cref="Warning"/>.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color WarningForeground
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of borders and separators.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color Border
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of the borders of input fields.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color Input
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the colour of the focus ring.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color Ring
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the fill for selected items and rows.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color Selection
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the fill behind selected text.</summary>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public required Color SelectedTextBackground
    {
        get;
        init => field = Role(value);
    }

    /// <summary>Gets the ink of selected glyphs, or null to preserve the ordinary color of each glyph.</summary>
    /// <remarks>Assigning a color uses that color for active selections, even with a transparent fill,
    /// and for inactive selections with a visible fill.</remarks>
    /// <exception cref="ArgumentException">Set to <see cref="Color.Empty"/>, which is not a colour.</exception>
    public Color? SelectedTextForeground
    {
        get;
        init
        {
            field = value is { } ink ? Role(ink) : null;
            HasShippedSelectedTextForeground = false;
        }
    }

    internal bool HasShippedSelectedTextForeground { get; init; }

    internal (Color Fill, Color Ink) ResolveTextSelection(bool active, Color ordinaryInk)
    {
        Color fill = active ? SelectedTextBackground : Mix(SelectedTextBackground, Background, InactiveSelectionAmount);
        if (SelectedTextForeground is not { } ink || (!active && (fill.A == 0 || fill.ToArgb() == Background.ToArgb())))
        {
            return (fill, Color.Empty);
        }
        if (!HasShippedSelectedTextForeground) { return (fill, ink); }
        // A translucent fill can blend with any backdrop, so its shipped ink cannot be contrast-corrected here.
        if (fill.A != byte.MaxValue) { return (fill, Color.Empty); }

        const double minimumContrast = 4.5;
        if (active || Contrast(Luminance(ink), fill) >= minimumContrast) { return (fill, ink); }
        if (ordinaryInk.A == byte.MaxValue && Contrast(Luminance(ordinaryInk), fill) >= minimumContrast)
        {
            return (fill, ordinaryInk);
        }
        return (fill, Contrast(0, fill) >= Contrast(1, fill) ? Color.Black : Color.White);
    }

    /// <summary>Gets how far hover moves a colour toward <see cref="Foreground"/>, from 0 to 1. The shipped themes use 0.12.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set outside 0 to 1.</exception>
    public required float HoverAmount
    {
        get;
        init => field = Amount(value);
    }

    /// <summary>Gets how far a press moves a colour toward <see cref="Foreground"/>, from 0 to 1. The shipped themes use 0.22.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set outside 0 to 1.</exception>
    public required float PressedAmount
    {
        get;
        init => field = Amount(value);
    }

    /// <summary>Gets how far Busy moves a colour toward <see cref="Background"/>, from 0 to 1. The shipped themes use 0.35.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set outside 0 to 1.</exception>
    public required float BusyAmount
    {
        get;
        init => field = Amount(value);
    }

    /// <summary>Gets how far disabling moves a colour toward <see cref="Background"/>, from 0 to 1. The shipped themes use 0.60.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set outside 0 to 1.</exception>
    public required float DisabledAmount
    {
        get;
        init => field = Amount(value);
    }

    /// <summary>Gets how far disabling moves a text colour toward <see cref="Background"/>, from 0 to 1; shipped: 0.55.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set outside 0 to 1.</exception>
    public required float DisabledTextAmount
    {
        get;
        init => field = Amount(value);
    }

    /// <summary>
    /// Gets how far a selection whose control does not have keyboard focus moves its fill toward
    /// <see cref="Background"/>, from 0 to 1; shipped: 0.25.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Set outside 0 to 1.</exception>
    public required float InactiveSelectionAmount
    {
        get;
        init => field = Amount(value);
    }

    /// <summary>Gets the selection colour of a control without keyboard focus (sections 11 and 17).</summary>
    internal Color InactiveSelection => Mix(Selection, Background, InactiveSelectionAmount);

    /// <summary>Gets the font for the default text font: Inter 13 px in the shipped themes.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public required Font Font
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
        }
    }

    /// <summary>Gets the font for secondary text, tooltips, status and error messages: Inter 12 px in the shipped themes.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public required Font SmallFont
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
        }
    }

    /// <summary>Gets the font for dialog titles: Inter 14 px semibold in the shipped themes.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public required Font TitleFont
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
        }
    }

    /// <summary>Gets the font for section headers, drawn uppercase in <see cref="MutedForeground"/>; shipped: Inter 11 semibold.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public required Font SectionHeaderFont
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
        }
    }

    /// <summary>Gets the font for code and data editors: JetBrains Mono 13 px in the shipped themes.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public required Font MonospaceFont
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
        }
    }

    /// <summary>Gets the shadow under popovers: menus, dropdown lists and tooltips.</summary>
    /// <remarks><see cref="RectangleShadow.None"/> draws no shadow.</remarks>
    /// <exception cref="ArgumentException">Set to a default value, whose colour is <see cref="Color.Empty"/>.</exception>
    public required RectangleShadow PopoverShadow
    {
        get;
        init => field = Shadow(value);
    }

    /// <summary>Gets the shadow under dialogs that draw their own frame.</summary>
    /// <remarks><see cref="RectangleShadow.None"/> draws no shadow.</remarks>
    /// <exception cref="ArgumentException">Set to a default value, whose colour is <see cref="Color.Empty"/>.</exception>
    public required RectangleShadow DialogShadow
    {
        get;
        init => field = Shadow(value);
    }

    /// <summary>Gets the sizes, spacing and borders controls derive their geometry from.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public required ThemeMetrics Metrics
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
        }
    }

    /// <summary>Gets the colour a control in <paramref name="state"/> paints for the role <paramref name="role"/>.</summary>
    /// <param name="role">The base colour, normally one of this theme's roles.</param>
    /// <param name="state">The control's visible interaction state.</param>
    /// <returns>
    /// The role mixed toward <see cref="Foreground"/> for hover and press, or toward <see cref="Background"/> for Busy and disabled.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="role"/> is <see cref="Color.Empty"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="state"/> is not a defined state.</exception>
    public Color StateColor(Color role, VisualState state) => state switch
    {
        VisualState.Default => Role(role),
        VisualState.Hovered => Mix(Role(role), Foreground, HoverAmount),
        VisualState.Pressed => Mix(Role(role), Foreground, PressedAmount),
        VisualState.Busy => Mix(Role(role), Background, BusyAmount),
        VisualState.Disabled => Mix(Role(role), Background, DisabledAmount),
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown visual state."),
    };

    /// <summary>Gets the text colour a control in <paramref name="state"/> paints for the text colour <paramref name="text"/>.</summary>
    /// <param name="text">The base text colour.</param>
    /// <param name="state">The control's visible interaction state.</param>
    /// <returns>The text colour, mixed toward <see cref="Background"/> only when disabled.</returns>
    /// <exception cref="ArgumentException"><paramref name="text"/> is <see cref="Color.Empty"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="state"/> is not a defined state.</exception>
    public Color StateTextColor(Color text, VisualState state) => state switch
    {
        VisualState.Disabled => Mix(Role(text), Background, DisabledTextAmount),
        VisualState.Default or VisualState.Hovered or VisualState.Pressed or VisualState.Busy => Role(text),
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown visual state."),
    };

    internal Color LightActionBusyColor(Color role) => Mix(role, Background, ShippedThemes.LightActionBusyAmount);

    internal Color LinkTextColor()
    {
        const double readableContrast = 4.5;
        double background = Luminance(Background);
        if (Primary.A != 255 || Background.A != 255 || Contrast(background, Primary) >= readableContrast)
        {
            return Primary;
        }

        var mixed = Mix(Primary, Foreground, 0.25f);
        return Contrast(background, mixed) >= readableContrast ? mixed : Foreground;
    }

    internal Color PrimaryButtonStateColor(VisualState state)
    {
        if (state is not (VisualState.Hovered or VisualState.Pressed) ||
            Primary.A != 255 || PrimaryForeground.A != 255 || Foreground.A != 255 || Background.A != 255)
        {
            return StateColor(Primary, state);
        }

        var hover = Mix(Primary, Foreground, HoverAmount);
        var pressed = Mix(Primary, Foreground, PressedAmount);
        double caption = Luminance(PrimaryForeground);
        double baseline = Contrast(caption, Primary);
        if (Contrast(caption, hover) < baseline && Contrast(caption, pressed) < baseline)
        {
            var alternateHover = Mix(Primary, Background, HoverAmount);
            var alternatePressed = Mix(Primary, Background, PressedAmount);
            if (Contrast(caption, alternateHover) > baseline && Contrast(caption, alternatePressed) > baseline)
            {
                return state == VisualState.Hovered ? alternateHover : alternatePressed;
            }
        }

        return state == VisualState.Hovered ? hover : pressed;
    }

    private static readonly double[] _linearSrgb = CreateLinearSrgb();

    private static double[] CreateLinearSrgb()
    {
        var channels = new double[256];
        for (int index = 0; index < channels.Length; index++)
        {
            double encoded = index / 255.0;
            channels[index] = encoded <= 0.04045 ? encoded / 12.92 : Math.Pow((encoded + 0.055) / 1.055, 2.4);
        }
        return channels;
    }

    internal bool PrefersLightCaptionGlyphs => ReadableInk(WindowSurface.IsEmpty ? Background : WindowSurface) == Color.White;

    internal static Color ReadableInk(Color fill) => Contrast(1, fill) > Contrast(0, fill) ? Color.White : Color.Black;

    private static double Luminance(Color color) =>
        (0.2126 * _linearSrgb[color.R]) + (0.7152 * _linearSrgb[color.G]) + (0.0722 * _linearSrgb[color.B]);

    private static double Contrast(double caption, Color fill)
    {
        double background = Luminance(fill);
        return (Math.Max(caption, background) + 0.05) / (Math.Min(caption, background) + 0.05);
    }

    // Mixes encoded sRGB components, alpha included, the convention section 16 fixes for blending.
    private static Color Mix(Color from, Color to, float amount) => Color.FromArgb(
        Lerp(from.A, to.A, amount),
        Lerp(from.R, to.R, amount),
        Lerp(from.G, to.G, amount),
        Lerp(from.B, to.B, amount));

    private static int Lerp(byte from, byte to, float amount) =>
        (int)MathF.Round(from + ((to - from) * amount), MidpointRounding.AwayFromZero);

    private static Color Role(Color value)
    {
        if (value.IsEmpty)
        {
            throw new ArgumentException("Color.Empty is not a colour; theme colours must be set.", nameof(value));
        }

        return value;
    }

    private static RectangleShadow Shadow(RectangleShadow value)
    {
        // Edge case: default(RectangleShadow) bypasses its validating constructor and carries Color.Empty.
        if (value.Color.IsEmpty)
        {
            throw new ArgumentException("A theme shadow needs a colour; use RectangleShadow.None for no shadow.", nameof(value));
        }

        return value;
    }

    private static float Amount(float value)
    {
        // Edge case: NaN fails both comparisons, so it is rejected too.
        if (!(value >= 0f && value <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "A mix amount is from 0 to 1.");
        }

        return value;
    }

    /// <summary>Gets the White or Black theme for <paramref name="appearance"/>, its Accent following the system's.</summary>
    internal static Theme ForAppearance(SystemAppearance appearance)
    {
        var basis = appearance.IsDark ? Black : White;
        return appearance.Accent.IsEmpty ? basis : basis with { Accent = appearance.Accent };
    }

    /// <summary>
    /// Gets the framework default for a control in no window: the theme for the running application's system appearance, or
    /// White when no appearance is available.
    /// </summary>
    internal static Theme DetachedDefault => Application.Current?.ResolveTheme(Default) ?? White;
}
