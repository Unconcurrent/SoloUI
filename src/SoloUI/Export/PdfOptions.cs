using System.Drawing;

namespace SoloUI.Export;

/// <summary>Paper dimensions in physical points, where one inch is 72 points.</summary>
public readonly record struct PdfPageSize(float WidthPoints, float HeightPoints)
{
    /// <summary>Gets ISO A4 in portrait orientation.</summary>
    public static PdfPageSize A4 => new(210 * 72f / 25.4f, 297 * 72f / 25.4f);
    /// <summary>Gets US Letter in portrait orientation.</summary>
    public static PdfPageSize Letter => new(612, 792);
}

/// <summary>Chooses how to interpret the supplied paper axes.</summary>
public enum PdfOrientation
{
    /// <summary>Use the dimensions in their given order.</summary>
    AsSpecified,
    /// <summary>Use the shorter dimension for the width.</summary>
    Portrait,
    /// <summary>Use the longer dimension for the width.</summary>
    Landscape,
}

/// <summary>Chooses the size at which the control is measured and arranged.</summary>
public enum PdfPageLayout
{
    /// <summary>Lay out at the printable size.</summary>
    Reflow,
    /// <summary>Lay out at the authored size and scale uniformly to fit.</summary>
    Fit,
}

/// <summary>Controls the reserved footer and its page number.</summary>
public enum PdfPageNumbering
{
    /// <summary>Omit the footer.</summary>
    None,
    /// <summary>Print the page number and total.</summary>
    PageOfTotal,
}

/// <summary>Physical paper settings and drawing inputs for one PDF.</summary>
/// <param name="Paper">The full paper size in points.</param>
/// <param name="MarginsPoints">Left, top, right and bottom margins in points. Defaults to 36 points.</param>
/// <param name="Orientation">The orientation of the paper.</param>
/// <param name="Layout">Whether to reflow or fit.</param>
/// <param name="AuthoredSize">The logical Fit size. A shown Window uses the size of the captured client.</param>
/// <param name="Theme">A job theme override. A shown Window uses its captured effective theme.</param>
/// <param name="PageNumbers">Whether to print page numbers.</param>
/// <param name="RasterDpi">Pixels per inch for custom raster painting. A shown Window uses its screen raster.</param>
public sealed record PdfOptions(PdfPageSize Paper, Thickness? MarginsPoints = null, PdfOrientation Orientation = PdfOrientation.AsSpecified,
    PdfPageLayout Layout = PdfPageLayout.Reflow, SizeF? AuthoredSize = null, Theme? Theme = null,
    PdfPageNumbering PageNumbers = PdfPageNumbering.None, int RasterDpi = 144);
