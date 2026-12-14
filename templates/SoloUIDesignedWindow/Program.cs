using SoloUI;
using SoloUIDesignedWindow;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        using var window = new MainWindow();
        using var application = new Application();
        var result = application.Run(window);
        if (result.IsSuccess) { return 0; }
        Console.Error.WriteLine(result.Error.Message);
        return 1;
    }
}
