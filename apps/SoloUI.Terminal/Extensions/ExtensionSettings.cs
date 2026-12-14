using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Terminal.Extensions;

internal sealed class ExtensionSettings : IAsyncDisposable
{
    private readonly TerminalExtensions _extensions;
    private readonly Dispatcher _dispatcher;
    private readonly TabView _sections;
    private readonly string? _originDirectory;
    private readonly Guid _windowId;
    private readonly Action<LoadedExtension> _onEnable;
    private readonly TextBox _path = new() { Name = "ExtensionPath", Placeholder = "Folder or ZIP path" };
    private readonly Label _status = new() { Name = "ExtensionStatus", Wrapping = TextWrapping.Wrap };
    private readonly StackPanel _packages = new() { Spacing = 6 };
    private readonly BundledExtension[] _bundled = BundledExtension.Discover(ExtensionBindings.AuthoringDirectory).ToArray();
    private readonly Dictionary<TabPage, ExtensionView> _pages = [];
    private bool _disposed;
    private bool _changing;

    internal ExtensionSettings(Application application, TabView sections, string? originDirectory, Guid windowId,
        Action<LoadedExtension> onEnable)
    {
        _extensions = TerminalExtensions.For(application);
        _dispatcher = application.Dispatcher;
        _sections = sections;
        _originDirectory = originDirectory;
        _windowId = windowId;
        _onEnable = onEnable;
        var panel = new StackPanel { Spacing = 10, Padding = new(12) };
        panel.Controls.Add(new Label { Text = "Load a folder or ZIP with an index.ts at its root.", Wrapping = TextWrapping.Wrap });
        panel.Controls.Add(_path);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var load = new Button { Text = "Load or reload", Name = "LoadExtension" };
        var disable = new Button { Text = "Disable", Name = "DisableExtension", Style = ButtonStyle.Secondary };
        load.Enabled = disable.Enabled = ExtensionRuntime.IsSupported;
        if (!load.Enabled) _status.Text = "QuickJS is unavailable for this build.";
        actions.Controls.Add(load);
        actions.Controls.Add(disable);
        panel.Controls.Add(actions);
        panel.Controls.Add(_status);
        panel.Controls.Add(_packages);
        Page = new TabPage { Text = "Extensions", Content = new ScrollView { Content = panel } };
        load.Click += (_, _) => { _dispatcher.Post(() => ChangeAsync(load: true)); return default; };
        disable.Click += (_, _) => { _dispatcher.Post(() => ChangeAsync(load: false)); return default; };
        _extensions.Changed += Refresh;
        _sections.SelectedIndexChanged += SelectionChanged;
        Refresh();
    }

    internal TabPage Page { get; }

    private ValueTask SelectionChanged(object sender, EventArgs args)
    {
        if (_sections.SelectedPage is { } page && _pages.TryGetValue(page, out var view)) _dispatcher.Post(view.OpenAsync);
        return default;
    }

    private async ValueTask ChangeAsync(bool load, BundledExtension? bundled = null)
    {
        if (_disposed || _changing) return;
        string path = bundled?.Path ?? _path.Text.Trim();
        if (path.Length == 0) { _status.Text = "Enter the folder or ZIP path."; return; }
        _changing = true;
        _status.Text = load ? "Loading…" : "Disabling…";
        try
        {
            string summary;
            if (load)
            {
                var extension = await _extensions.LoadAsync(path, _onEnable);
                summary = bundled is null ? $"Loaded {Path.GetFileName(extension.Path)}." : $"{bundled.Title} enabled.";
            }
            else summary = await _extensions.DisableAsync(path) ? "Extension disabled." : "This package is not loaded.";
            if (!_disposed) _status.Text = summary;
        }
        catch (Exception error) when (ExtensionRuntime.IsLoadError(error) || error is OperationCanceledException)
        {
            if (!_disposed) _status.Text = FormatFailure(error);
        }
        finally { _changing = false; }
    }

    private void Refresh()
    {
        if (_disposed) return;
        var active = _extensions.Loaded.ToArray();
        foreach (var pair in _pages.Where(pair => !active.Contains(pair.Value.Extension)).ToArray())
        {
            _pages.Remove(pair.Key);
            _sections.Pages.Remove(pair.Key);
            _ = pair.Value.DisposeAsync().AsTask();
            pair.Key.Dispose();
        }
        foreach (var control in _packages.Controls.ToArray()) control.Dispose();
        foreach (var package in _bundled)
            AddBundledPackage(package, active.Any(extension => TerminalExtensions.PackagePaths.Equals(extension.Path, package.Path)));
        foreach (var extension in active)
        {
            if (!_bundled.Any(package => TerminalExtensions.PackagePaths.Equals(extension.Path, package.Path)))
            {
                var pick = new Button
                {
                    Text = Path.GetFileName(extension.Path),
                    ToolTipText = extension.Path,
                    Style = ButtonStyle.Secondary,
                };
                pick.Click += (_, _) => { _path.Text = extension.Path; return default; };
                _packages.Controls.Add(pick);
            }
            foreach (var command in extension.Commands)
                _packages.Controls.Add(new Label { Text = $"Command: {command.Title}" });
            if (_pages.Values.Any(view => view.Extension == extension)) continue;
            foreach (var contribution in extension.Settings)
            {
                var view = new ExtensionView(extension, contribution, _originDirectory, _windowId, _dispatcher);
                _pages.Add(view.Page, view);
                _sections.Pages.Add(view.Page);
            }
        }
    }

    private void AddBundledPackage(BundledExtension package, bool enabled)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Controls.Add(new Label { Text = package.Title, VerticalAlignment = Alignment.Center });
        var toggle = new Button
        {
            Name = "ToggleExtension-" + Path.GetFileName(package.Path),
            Text = enabled ? "Disable" : "Enable",
            Enabled = ExtensionRuntime.IsSupported,
            Style = ButtonStyle.Secondary,
        };
        toggle.Click += (_, _) => { _dispatcher.Post(() => ChangeAsync(load: !enabled, package)); return default; };
        row.Controls.Add(toggle);
        _packages.Controls.Add(row);
    }

    internal static string FormatFailure(Exception error) => error is QuickJS.Aot.TypeScript.TypeScriptCompilationException compile
        ? string.Join(Environment.NewLine, compile.Diagnostics.Select(item => $"{item.FileName}:{item.Line}:{item.Column} {item.Message}"))
        : error.Message;

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        _extensions.Changed -= Refresh;
        _sections.SelectedIndexChanged -= SelectionChanged;
        foreach (var view in _pages.Values) await view.DisposeAsync();
        _pages.Clear();
    }
}
