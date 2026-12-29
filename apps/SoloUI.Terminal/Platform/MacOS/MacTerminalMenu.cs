using System.Reflection;

namespace SoloUI.Terminal.Platform.MacOS;

internal static class MacTerminalMenu
{
    internal static void Configure(Application application)
    {
        var assembly = typeof(Program).Assembly;
        string? copyright = assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;
        string? timestamp = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "SoloTermBuildTimestamp")?.Value;
        application.ConfigureMacApplicationMenu("SoloTerm", Program.ReleaseVersion, copyright, $"Built {timestamp}", () =>
            application.Dispatcher.Post(async () =>
            {
                var active = application.Hosts.FirstOrDefault(host => host.Window?.IsActive == true)?.Window;
                var terminal = active as TerminalWindow ?? application.Hosts.Select(host => host.Window)
                    .OfType<TerminalWindow>().FirstOrDefault();
                if (terminal is not null) { await terminal.ShowUpdates(active ?? terminal); }
            }));
    }
}
