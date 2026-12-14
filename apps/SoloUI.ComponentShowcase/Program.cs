using SoloUI;
using SoloUI.ComponentShowcase;

// The component showcase: every component's page, a list to move between them, and a theme button.
//
//   dotnet run --project apps/SoloUI.ComponentShowcase                      opens the showcase
//   dotnet run --project apps/SoloUI.ComponentShowcase -- --page TableView  opens it on one page
//   dotnet run --project apps/SoloUI.ComponentShowcase -- --theme dark      starts in the dark theme (system, light or dark)
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
#if DEBUG
        if (args.Contains("--design-demo"))
        {
            return SoloUI.ComponentShowcase.DesignerDemo.DesignerDemoWindow.Run();
        }
#endif
        using var app = new Application();
        using var shell = new ShowcaseShell();
        using var window = shell.CreateWindow();

        if (Option("--theme") is { } theme && !shell.UseTheme(theme))
        {
            Console.Error.WriteLine("No theme named " + theme + "; use system, light or dark.");
            return 2;
        }

        if (!shell.Show(Option("--page") ?? ShowcaseCatalog.Pages[0].Name))
        {
            var names = string.Join(", ", ShowcaseCatalog.Pages.Select(page => page.Name));
            Console.Error.WriteLine("No page named " + Option("--page") + ". Pages: " + names);
            return 2;
        }

        var result = app.Run(window);
        if (!result.IsSuccess)
        {
            Console.Error.WriteLine("The showcase could not run: " + result.Error.Message);
            return 1;
        }

        return 0;

        string? Option(string name) =>
            Array.IndexOf(args, name) is var at and >= 0 && at + 1 < args.Length ? args[at + 1] : null;
    }
}
