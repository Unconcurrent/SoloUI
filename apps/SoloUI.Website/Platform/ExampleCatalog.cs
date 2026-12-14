namespace SoloUI.Website;

internal static partial class ExampleCatalog
{
    internal static Window Create(string key, int width) => key switch
    {
        "canvas" => CanvasExample.Create(width),
        "bar-chart" => BarChartExample.Create(width),
        "data" => DataExample.Create(width),
        "layout" => LayoutExample.Create(width),
        "text" => TextExample.Create(width),
        "commands" => CommandsExample.Create(width),
        "first-window" => global::Program.Create(),
        _ => Article(key, width),
    };

    private static partial Window Article(string key, int width);
}
