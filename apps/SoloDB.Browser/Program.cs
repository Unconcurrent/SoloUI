using SoloUI;

namespace SoloDB.Browser;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        using var updates = WindowsUpdates.Installed();
        using var running = updates?.TrackWindow();
        int result = Run(args, updates);
        if (result == 0 && updates != null)
        {
            try { updates.Finish(running!); }
            catch (Exception error) when (WindowsUpdates.IsUpdateError(error) || error is System.ComponentModel.Win32Exception)
            {
                Console.Error.WriteLine("SoloDB Browser could not launch Setup. " + error.Message);
            }
        }
        return result;
    }

    private static int Run(string[] args, WindowsUpdates? updates)
    {
        using var app = new Application
        {
            DesktopFileId = "solodb-browser",
            DefaultWindowIcon = SoloUI.Drawing.Icon.FromResource(typeof(Program), "solodb-browser.png").Value
        };
        using var session = new BrowserSession();
        using var window = new BrowserWindow(app, session, updates);
        app.ConfigureMacApplicationMenu("SoloDB Browser", BrowserWindow.ReleaseVersion, showAbout: () => _ = window.ShowAbout());
        app.ConfigureMacMenuBar(window.Commands);
        if (args.Length > 0) app.Dispatcher.Post(() => _ = window.OpenDatabaseAsync(args[0]));
        var result = app.Run(window);
        if (result.IsSuccess) return 0;
        Console.Error.WriteLine("SoloDB Browser could not run: " + result.Error.Message);
        return 1;
    }
}
