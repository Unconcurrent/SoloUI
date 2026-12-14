namespace SoloUI.Text;

/// <summary>Controls logical line layout without depending on a window scale or theme.</summary>
/// <remarks>The default value is unbounded, unwrapped text with natural font metrics.</remarks>
public readonly struct TextLayoutOptions : IEquatable<TextLayoutOptions>
{
    private readonly float? _maximumWidth;

    /// <summary>Gets the wrapping and trimming width in logical units; the default is positive infinity.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative or NaN.</exception>
    public float MaximumWidth
    {
        get => _maximumWidth ?? float.PositiveInfinity;
        init
        {
            if (float.IsNaN(value) || value < 0) { throw new ArgumentOutOfRangeException(nameof(value)); }
            _maximumWidth = value;
        }
    }

    /// <summary>Gets whether lines wrap at word boundaries, then grapheme boundaries when a word is too wide.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined wrapping mode.</exception>
    public TextWrapping Wrapping
    {
        get;
        init
        {
            if (value is not (TextWrapping.NoWrap or TextWrapping.Wrap)) { throw new ArgumentOutOfRangeException(nameof(value)); }
            field = value;
        }
    }

    /// <summary>Gets whether text exceeding the width or line limit ends in an ellipsis.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined trimming mode.</exception>
    public TextTrimming Trimming
    {
        get;
        init
        {
            if (value is not (TextTrimming.None or TextTrimming.CharacterEllipsis))
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            field = value;
        }
    }

    /// <summary>Gets how shorter lines align within the measured text width; the default is Start.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is Stretch or is not a defined alignment.</exception>
    public Alignment HorizontalAlignment
    {
        get;
        init
        {
            if (value is not (Alignment.Start or Alignment.Center or Alignment.End))
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            field = value;
        }
    }

    /// <summary>Gets the line limit, or null for all lines.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is zero or negative.</exception>
    public int? MaximumLineCount
    {
        get;
        init
        {
            if (value is <= 0) { throw new ArgumentOutOfRangeException(nameof(value)); }
            field = value;
        }
    }

    /// <summary>Gets a literal logical line height, or null for natural font metrics.</summary>
    /// <remarks>This explicit value is not scaled with a theme font size.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is nonpositive or non-finite.</exception>
    public float? LineHeight
    {
        get;
        init
        {
            if (value is { } height && (!(height > 0) || !float.IsFinite(height)))
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            field = value;
        }
    }

    internal bool TabularDigits { get; init; }

    /// <inheritdoc/>
    public bool Equals(TextLayoutOptions other) => MaximumWidth == other.MaximumWidth && Wrapping == other.Wrapping
        && Trimming == other.Trimming && HorizontalAlignment == other.HorizontalAlignment
        && MaximumLineCount == other.MaximumLineCount && LineHeight == other.LineHeight && TabularDigits == other.TabularDigits;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is TextLayoutOptions options && Equals(options);
    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(MaximumWidth, (int)Wrapping, (int)Trimming,
        (int)HorizontalAlignment, MaximumLineCount.GetValueOrDefault(), LineHeight.GetValueOrDefault(), TabularDigits);
    /// <summary>Compares all effective layout options, including default values.</summary>
    public static bool operator ==(TextLayoutOptions left, TextLayoutOptions right) => left.Equals(right);
    /// <summary>Compares all effective layout options for inequality.</summary>
    public static bool operator !=(TextLayoutOptions left, TextLayoutOptions right) => !left.Equals(right);
}
