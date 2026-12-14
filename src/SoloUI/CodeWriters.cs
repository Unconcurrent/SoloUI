using System.Drawing;
using System.Globalization;
using System.Text;
using SoloUI.Text;

namespace SoloUI;

/// <summary>Writers for ordinary control values in generated C#.</summary>
public static class CodeWriters
{
    /// <summary>Writes a C# string literal preserving its UTF-16 contents.</summary>
    public static string StringLiteral(DesignWriteContext context, string value)
    {
        var result = new StringBuilder(value.Length + 2);
        result.Append('"');
        foreach (var character in value)
        {
            if (character is >= ' ' and <= '~' && character is not ('"' or '\\'))
            {
                result.Append(character);
            }
            else
            {
                result.Append("\\u");
                result.Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
            }
        }

        return result.Append('"').ToString();
    }

    internal static void AppendBoundedStringExpression(StringBuilder output, ReadOnlySpan<char> escaped, string indent)
    {
        // Leave room for the indent, two quotes and an operator or separator.
        int bodyColumns = 136 - indent.Length;
        do
        {
            int end = 0;
            while (end < escaped.Length)
            {
                // Each backslash in a StringLiteral begins a six-column UTF-16 escape.
                int width = escaped[end] == '\\' ? 6 : 1;
                if (end + width > bodyColumns) { break; }
                end += width;
            }
            output.Append(indent).Append('"').Append(escaped[..end]).Append('"');
            escaped = escaped[end..];
            if (!escaped.IsEmpty) { output.AppendLine(" +"); }
        } while (!escaped.IsEmpty);
    }

    /// <summary>Writes an ordinary Boolean literal.</summary>
    public static string Boolean(DesignWriteContext context, bool value) => value ? "true" : "false";

    /// <summary>Writes an integer literal.</summary>
    public static string WholeNumber(DesignWriteContext context, int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Writes a single-precision numeric expression.</summary>
    public static string Number(DesignWriteContext context, float value) => Single(value);

    /// <summary>Writes a point in logical units.</summary>
    public static string Point(DesignWriteContext context, PointF value) =>
        $"new global::System.Drawing.PointF({Single(value.X)}, {Single(value.Y)})";

    /// <summary>Writes a logical size.</summary>
    public static string Size(DesignWriteContext context, SizeF value) =>
        $"new global::System.Drawing.SizeF({Single(value.Width)}, {Single(value.Height)})";

    /// <summary>Writes padding or margin in logical units.</summary>
    public static string Spacing(DesignWriteContext context, Thickness value) =>
        $"new global::SoloUI.Thickness({Single(value.Left)}, {Single(value.Top)}, {Single(value.Right)}, {Single(value.Bottom)})";

    /// <summary>Writes a specified color, preserving explicit transparency.</summary>
    public static string Color(DesignWriteContext context, Color value) => value.IsEmpty
        ? "global::System.Drawing.Color.Empty"
        : $"global::System.Drawing.Color.FromArgb({WholeNumber(context, value.ToArgb())})";

    /// <summary>Writes a font request, using the output scope for shared values.</summary>
    public static string Font(DesignWriteContext context, Font value) => context.Font(value);

    /// <summary>Writes a theme request, using the output scope for shared custom values.</summary>
    public static string Theme(DesignWriteContext context, Theme value) => context.Theme(value);

    internal static string WriteIcon(DesignWriteContext context, Drawing.Icon? icon)
    {
        if (icon is null)
        {
            return "null";
        }
        if (context.RegisteredResource(icon) is { } existing) { return existing; }

        string literal = StringLiteral(context, icon.Origin?.Value ?? string.Empty);
        var expression = icon.Origin switch
        {
            { Kind: Drawing.ArtworkOriginKind.Lucide } => $"global::SoloUI.Drawing.Lucide.Get({literal})",
            { Kind: Drawing.ArtworkOriginKind.Svg } => $"global::SoloUI.Drawing.Icon.FromSvg({literal}).Value",
            { Kind: Drawing.ArtworkOriginKind.File } => $"global::SoloUI.Drawing.Icon.FromFile({literal}).Value",
            { Kind: Drawing.ArtworkOriginKind.Resource, ResourceOwner.FullName: { } owner } =>
                $"global::SoloUI.Drawing.Icon.FromResource(typeof(global::{CSharpNames.ReflectedTypeName(owner)})," +
                Environment.NewLine + $"                    {literal}).Value",
            _ when icon.Image is { } bitmap => WriteBitmapIcon(context, bitmap),
            _ => throw new InvalidOperationException("The icon does not have an authoring source."),
        };
        return context.SharedResource(icon, expression);
    }

    internal static bool HasIconSource(Drawing.Icon icon) =>
        icon.Image is not null ||
        icon.Origin is { Kind: Drawing.ArtworkOriginKind.Lucide or Drawing.ArtworkOriginKind.Svg or Drawing.ArtworkOriginKind.File }
            or { Kind: Drawing.ArtworkOriginKind.Resource, ResourceOwner.FullName: not null };

    private static string WriteBitmapIcon(DesignWriteContext context, Drawing.Bitmap bitmap)
    {
        string data = StringLiteral(context, Convert.ToBase64String(bitmap.Pixels));
        string size = FormattableString.Invariant($"{bitmap.Width}, {bitmap.Height}");
        return $"global::SoloUI.Drawing.Icon.FromBitmap(new global::SoloUI.Drawing.Bitmap({size}, " +
            $"global::System.Convert.FromBase64String({data})))";
    }

    private static string Single(float value) => value switch
    {
        float.NaN => "float.NaN",
        float.PositiveInfinity => "float.PositiveInfinity",
        float.NegativeInfinity => "float.NegativeInfinity",
        _ => value.ToString("R", CultureInfo.InvariantCulture) + "f",
    };
}
