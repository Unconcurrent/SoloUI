using System.Drawing;

namespace PackageConsumer;

internal static class InspectorConsole
{
    private static async Task<int> Main(string[] args)
    {
        float width = args.Length > 0 ? float.Parse(args[0], System.Globalization.CultureInfo.InvariantCulture) : 1280;
        float height = args.Length > 1 ? float.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 800;
        using var host = new HeadlessApplication();
        using var window = OrderEditor.Create(host.Application);
        host.Show(window, new SizeF(width, height));
        while (Console.ReadLine() is { } request)
        {
            string result = await host.CompleteAsync(host.Inspector.ExecuteAsync(request), TimeSpan.FromSeconds(61));
            Console.WriteLine(result);
        }
        return 0;
    }
}
