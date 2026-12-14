using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using SoloUI.Controls;
using SoloUI.Designer;

namespace SoloUI.Website;

internal static partial class BrowserHost
{
    [JSExport]
    internal static string MountDesigner(string element, string inspector, bool workbench)
    {
        if (_browser is not { } browser) { return "The browser runtime is not ready."; }
        if (_designers.GetValueOrDefault(element) is { IsActive: true }) { return string.Empty; }
        bool existing = _mounts.TryGetValue(element, out var mountedWindow);
        Window window = mountedWindow ?? (workbench ? new WorkbenchWindow() : new GridWindow());
        window.Theme = Theme.White;
        bool retained = false;
        try
        {
            if (!existing)
            {
                var mounted = browser.Mount(window, element);
                if (!mounted.IsSuccess) { return mounted.Error.Message; }
            }
            var opened = DesignerSession.OpenHosted(window, new DesignCatalog(), "SoloUI.Website",
                workbench ? nameof(WorkbenchWindow) : nameof(GridWindow),
                (companion, isInspector) =>
                {
                    companion.Theme = Theme.White;
                    return browser.Mount(companion, isInspector ? inspector : element + "-toolbox");
                }, source => PublishSource(element, source));
            if (!opened.IsSuccess) { return opened.Error.Message; }
            var session = opened.Value;
            if (!workbench)
            {
                var grid = (Grid)window.Controls[1];
                session.PresentHostedInspector(grid,
                    (owner, member) => owner is Grid ? member.Name == nameof(Grid.Columns) ||
                        !session.HostedInspectorCompact && member.Name == nameof(Grid.ColumnWidths) :
                        member.Name is nameof(Label.Text) or nameof(Control.Font) or nameof(Control.Location) or nameof(Control.Size),
                    static control => control is CheckBox);
                foreach (var group in grid.Controls.OfType<GroupBox>())
                {
                    if (group.Content is CheckBox box) { session.ObserveHostedCheckBox(box); }
                }
            }
            _mounts[element] = window;
            _designers[element] = session;
            PublishSource(element, session.GeneratedSnapshot());
            retained = true;
            return string.Empty;
        }
        finally
        {
            if (!retained && !existing) { window.Dispose(); }
        }
    }

    [JSExport]
    internal static async Task<bool> LeaveDesigner(string element)
    {
        if (!_designers.TryGetValue(element, out var session) || !session.IsActive) { return true; }
        // As on F12, the Inspector can refuse to close while a draft is invalid.
        await session.Companion.CloseAsync();
        return !session.IsActive;
    }

    [JSExport]
    internal static void ConfigureDesigner(string element, bool compact)
    {
        if (_designers.TryGetValue(element, out var session)) { session.ConfigureHostedInspector(compact); }
    }

    [JSExport]
    internal static string Source(string element)
    {
        if (!_designers.TryGetValue(element, out var session)) { return string.Empty; }
        _ = session.FlushGeneratedSource();
        return session.GeneratedSource;
    }

    [JSExport]
    internal static void History(string element, bool redo)
    {
        if (_designers.TryGetValue(element, out var session)) { session.ReplayHostedHistory(redo); }
    }

    [JSImport("sourceChanged", "soloui-website")]
    private static partial void SourceChanged(string element, string source, string statements);

    private static void PublishSource(string element, WrittenSource source) =>
        SourceChanged(element, source.Source, JsonSerializer.Serialize(source.Statements, WebsiteJson.Default.WrittenStatementArray));
}
