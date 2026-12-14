using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.ComponentShowcase.Pages;

internal static class LinkLabelPage
{
    internal static Control Create()
    {
        var details = new Label { Text = "The collection has three items.", Wrapping = TextWrapping.Wrap };

        var status = new Label { Wrapping = TextWrapping.Wrap };
        return new StackPanel
        {
            Padding = new(16),
            Spacing = 8,
            CrossAlignment = Alignment.Start,
            Controls = [details, HelpLink(status), status, new LinkLabel { Text = "Disabled link", Enabled = false }],
        };
    }

    internal static LinkLabel HelpLink(Label status)
    {
        var help = new LinkLabel { Text = "Open .NET help", ShowNewWindowIndicator = true };
        help.Click += async (_, _) =>
        {
            if (Application.Current is { } app)
            {
                var result = await app.OpenUrlAsync(new Uri("https://learn.microsoft.com/dotnet/"));
                if (!status.IsDisposed)
                {
                    status.Text = result.IsSuccess ? "The system accepted the request." : result.Error.Message;
                }
            }
        };

        return help;
    }
}
