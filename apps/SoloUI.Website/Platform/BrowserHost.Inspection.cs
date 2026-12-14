using System.Text.Json;
using System.Text.Json.Serialization;
using System.Runtime.InteropServices.JavaScript;
using SoloUI.Controls;

namespace SoloUI.Website;

internal static partial class BrowserHost
{
    [JSExport]
    internal static string Inspect(string element, bool inspector)
    {
        Window? window = inspector && _designers.TryGetValue(element, out var designer) ? designer.Companion :
            _mounts.GetValueOrDefault(element);
        var states = new List<VisualState>();
        if (window is not null) { Collect(window, states); }
        return JsonSerializer.Serialize(states.ToArray(), WebsiteJson.Default.VisualStateArray);
    }

    private static void Collect(Control control, List<VisualState> states)
    {
        if (!control.Visible) { return; }
        var point = control.WindowOrigin;
        string? text = control switch
        {
            Label label => label.Text,
            Button button => button.Text,
            TextField field => field.Text,
            CheckBox box => box.Text,
            GroupBox group => group.Text,
            _ => null,
        };
        string? value = control switch
        {
            NumericBox number => number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            CheckBox box => box.IsChecked?.ToString(),
            Slider slider => slider.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            WebView page => page.Status.ToString(),
            _ => null,
        };
        states.Add(new(control.Name, control.GetType().Name, point.X, point.Y, control.Bounds.Width, control.Bounds.Height, text, value));
        foreach (var child in control.Children) { Collect(child, states); }
    }
}

internal sealed record VisualState(string? Name, string Kind, float X, float Y, float Width, float Height, string? Text, string? Value);

[JsonSerializable(typeof(VisualState[]))]
[JsonSerializable(typeof(CatalogGeometry))]
[JsonSerializable(typeof(SoloUI.Designer.WrittenStatement[]))]
internal sealed partial class WebsiteJson : JsonSerializerContext;
