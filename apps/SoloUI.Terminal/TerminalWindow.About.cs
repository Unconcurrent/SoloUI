using SoloUI.Controls;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private void AddTabListMenuCommands(Menu menu)
    {
        menu.Controls.Add(new Separator());
        var about = new MenuItem("About SoloTerm");
        about.Click += async (_, _) => await ShowAboutAsync();
        menu.Controls.Add(about);
    }

    private async Task ShowAboutAsync()
    {
        using var dialog = new Dialog
        {
            Title = "About SoloTerm",
            Size = new(420, 142),
            MinimumSize = new(320, 122)
        };
        var version = new Label
        {
            Text = $"SoloTerm {Program.ReleaseVersion}",
            Font = new("JetBrains Mono", 14, 600),
            Dock = Edges.Fill,
            VerticalTextAlignment = Alignment.Center
        };
        var close = new Button { Text = "Close", Size = new(92, 30), Dock = Edges.Bottom };
        close.Click += (_, _) => { dialog.DialogResult = DialogResult.Cancel; return default; };
        dialog.CancelButton = close;
        dialog.Controls.Add(new Panel { Dock = Edges.Fill, Padding = new(16), Controls = [version, close] });
        await dialog.ShowDialogAsync(this);
    }
}
