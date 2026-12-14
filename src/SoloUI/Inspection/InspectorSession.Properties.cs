using System.Drawing;
using System.Text.Json;

namespace SoloUI.Inspection;

public sealed partial class InspectorSession
{
    private List<InspectorProperty> Properties(InspectorTarget target)
    {
        var control = Validate(target).Control;
        var properties = new List<InspectorProperty>();
        if (Sensitive(control)) { return properties; }
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (DesignTable? table = control.Design; table is not null; table = table.BaseTable)
        {
            foreach (var member in table.Members)
            {
                if (member is not IDesignValue value || !names.Add(member.Name)) { continue; }
                bool declared = value.TryReadDeclared(control, out var declaration);
                properties.Add(new(member.Name, value.ValueType.Name, Describe(value.Read(control)),
                    declared ? Describe(declaration) : "inherited", CanParse(value.ValueType)));
            }
        }
        properties.Add(new("Window.Theme.Metrics.RowHeight", "Single", Describe(control.EffectiveTheme.Metrics.RowHeight),
            control.Window?.Theme is null ? "inherited" : "window theme", true));
        return properties;
    }

    private Result<InspectorEdit, InspectorException> EditRequest(InspectorTarget target, string name, JsonElement value)
    {
        if (name == "Window.Theme.Metrics.RowHeight") { return EditRowHeight(target, Scalar(value)); }
        return Run(() =>
        {
            var control = Validate(target).Control;
            for (DesignTable? table = control.Design; table is not null; table = table.BaseTable)
            {
                foreach (var entry in table.Members)
                {
                    if (entry.Name != name || entry is not IDesignValue member) { continue; }
                    return EditDeclaration(Target(control), name, member, ParseValue(value, member.ValueType), control);
                }
            }
            throw Failure("Unavailable", $"{name} is not a declared value of {control.Name}.");
        });
    }

    private static bool CanParse(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type == typeof(string) || type == typeof(bool) || type == typeof(float) || type == typeof(double) ||
            type == typeof(int) || type == typeof(SizeF) || type == typeof(PointF) || type == typeof(Thickness) ||
            type == typeof(Alignment) || type == typeof(Orientation) || type == typeof(Edges) || type == typeof(Color);
    }

    private static object? ParseValue(JsonElement value, Type declaredType)
    {
        var type = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
        if (value.ValueKind == JsonValueKind.Null && (type != declaredType || !type.IsValueType)) { return null; }
        if (type == typeof(string)) { return value.GetString(); }
        if (type == typeof(bool)) { return value.GetBoolean(); }
        if (type == typeof(float)) { return Scalar(value); }
        if (type == typeof(double))
        {
            double number = value.GetDouble();
            return double.IsFinite(number) ? number : throw Failure("InvalidValue", "A numeric input must be finite.");
        }
        if (type == typeof(int)) { return value.GetInt32(); }
        if (type == typeof(SizeF)) { return new SizeF(Number(value, "width"), Number(value, "height")); }
        if (type == typeof(PointF)) { return new PointF(Number(value, "x"), Number(value, "y")); }
        if (type == typeof(Thickness))
        { return new Thickness(Number(value, "left"), Number(value, "top"), Number(value, "right"), Number(value, "bottom")); }
        if (type == typeof(Color)) { return Color.FromArgb(value.GetInt32()); }
        if (type == typeof(Alignment) && Enum.TryParse<Alignment>(value.GetString(), out var alignment)) { return alignment; }
        if (type == typeof(Orientation) && Enum.TryParse<Orientation>(value.GetString(), out var orientation)) { return orientation; }
        if (type == typeof(Edges) && Enum.TryParse<Edges>(value.GetString(), out var edges)) { return edges; }
        throw Failure("Unavailable", "Use the typed Edit API for this declaration's value type.");
    }
}
