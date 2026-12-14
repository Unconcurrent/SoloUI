using System.Globalization;

namespace SoloUI.Controls;

internal static class FieldCulture
{
    internal static string Write(DesignWriteContext context, CultureInfo value)
    {
        // Lookup instances have a stable name. Preserve a declared custom formatter by its actual reference.
        return IsNamed(value)
            ? "global::System.Globalization.CultureInfo.GetCultureInfo(" + CodeWriters.StringLiteral(context, value.Name) + ")"
            : context.Reference(value);
    }

    internal static bool IsNamed(CultureInfo value) => ReferenceEquals(value, CultureInfo.GetCultureInfo(value.Name));
}
