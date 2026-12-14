namespace SoloUI;

/// <summary>The sizes, spacing and borders a theme gives controls, in logical units.</summary>
/// <remarks>
/// Controls derive their geometry from these values and never hard-code sizes. Derive a variant with <see langword="with"/>.
/// </remarks>
public sealed record ThemeMetrics
{
    internal bool RoundedOuterFocus { get; init; }
    /// <summary>
    /// Gets the line height of text in the theme's Font at its size, in logical units; the shipped themes use 18. Text in
    /// another size scales it by that size over the theme Font's, so a 40-unit font on 13-unit theme text gets 18 times 40
    /// over 13; families other than the monospace one scale the same way. An explicit layout line height is used as given.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float LineHeight
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>
    /// Gets the line height of text in the theme's MonospaceFont at its size, in logical units; the shipped themes use 20.
    /// Monospace text in another size scales it by that size over the MonospaceFont's; an explicit layout line height is
    /// used as given.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float MonospaceLineHeight
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>Gets the base spacing unit; margins and padding are multiples of it, in logical units. The shipped themes use 4.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float SpacingUnit
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>Gets the corner radius of rectangles, in logical units; radio buttons stay round. The shipped themes use 0.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a negative or non-finite value.</exception>
    public required float CornerRadius
    {
        get;
        init => field = NonNegative(value);
    }

    /// <summary>Gets the width of borders and separators, in logical units. The shipped themes use 1.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a negative or non-finite value.</exception>
    public required float BorderWidth
    {
        get;
        init => field = NonNegative(value);
    }

    /// <summary>Gets the width of the focus ring outline, in logical units. The shipped themes use 1.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float FocusRingWidth
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>Gets the gap between the control and its focus ring, in logical units. The shipped themes use 2.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a negative or non-finite value.</exception>
    public required float FocusRingOffset
    {
        get;
        init => field = NonNegative(value);
    }

    /// <summary>Gets the height of buttons, text boxes and single-line fields, in logical units. The shipped themes use 26.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float ControlHeight
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>Gets the row height of lists, trees and tables, in logical units. The shipped themes use 22.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float RowHeight
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>Gets the height of a menu item, in logical units. The shipped themes use 24.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float MenuItemHeight
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>Gets the height of a title bar SoloUI draws, in logical units. The shipped themes use 30.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float TitleBarHeight
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>Gets the height of a menu bar, in logical units. The shipped themes use 28.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float MenuBarHeight
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>Gets the height of a toolbar, in logical units. The shipped themes use 34.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float ToolbarHeight
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>Gets the height of a tab, in logical units. The shipped themes use 35.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float TabHeight
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>Gets the height of a status bar, in logical units. The shipped themes use 22.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float StatusBarHeight
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>Gets the thickness of a scroll bar, in logical units. The shipped themes use 12.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float ScrollBarSize
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>
    /// Gets the size of an icon in buttons, bars and the menu icon column, and of a check box or radio box, in logical
    /// units. The shipped themes use 16.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float IconSize
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>Gets the size of an icon inside fields, rows and tabs, in logical units. The shipped themes use 14.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float SmallIconSize
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>Gets the gap between an icon and its text, in logical units. The shipped themes use 6.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float IconGap
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>
    /// Gets the gap between dialog buttons, between a check box, radio or toggle and its label, and between tiles, in
    /// logical units. The shipped themes use 8.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float ItemGap
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>
    /// Gets the room left and right of the content of buttons, tabs, the status bar and menu item ends, in logical units.
    /// The shipped themes use 12.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float ButtonPadding
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>
    /// Gets the room left and right of the content of fields, list rows, table cells, dropdown items and the toolbar, in
    /// logical units. The shipped themes use 8.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float FieldPadding
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>Gets the room around the content of dialogs, in logical units. The shipped themes use 16.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float ContentPadding
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>Gets the room above and below the items of menus and dropdown lists, in logical units. The shipped themes use 4.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float PopupPadding
    {
        get;
        init => field = Positive(value);
    }

    /// <summary>Gets the indent of each tree level, in logical units. The shipped themes use 16.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a zero or negative or non-finite value.</exception>
    public required float Indent
    {
        get;
        init => field = Positive(value);
    }

    private static float Positive(float value)
    {
        // Edge case: NaN and infinities fail the comparison and are rejected.
        if (!(value > 0f && float.IsFinite(value)))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "The metric must be positive and finite.");
        }

        return value;
    }

    private static float NonNegative(float value)
    {
        // Edge case: NaN and infinities fail the comparison and are rejected.
        if (!(value >= 0f && float.IsFinite(value)))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "The metric must be finite and not negative.");
        }

        return value;
    }
}
