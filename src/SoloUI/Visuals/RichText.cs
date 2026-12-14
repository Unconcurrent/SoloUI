using SoloUI.Text;

namespace SoloUI.Visuals;

/// <summary>Presents coloured and styled ranges inside one selectable text source.</summary>
public sealed class RichText : Text
{
    private TextStyles _styles;

    /// <summary>Creates a styled presentation over one source. Style ranges are copied.</summary>
    public RichText(TextSource source, IEnumerable<TextStyleRange> ranges) : base(source, typeof(RichText))
    {
        ArgumentNullException.ThrowIfNull(ranges);
        _styles = new(ranges, source.Length);
    }

    private protected override TextStyles Styles => _styles;

    /// <summary>Replaces the style declarations without changing the text or its selection.</summary>
    public void SetStyles(IEnumerable<TextStyleRange> ranges)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        Control? owner = Owner;
        if (owner is not null) { owner.VerifyPartOwnerAccess(); }
        else { VerifyAvailable(); }

        using var read = Source.Read();
        TextStyles styles = new(ranges, read.Length);
        if (!ReferenceEquals(owner, Owner))
        {
            throw new InvalidOperationException("The text presentation changed owners during style enumeration.");
        }
        if (owner is not null) { owner.VerifyPartOwnerAccess(); }
        else { VerifyAvailable(); }
        _styles = styles;
        owner?.Invalidate(Affects.Measure | Affects.Paint);
    }
}
