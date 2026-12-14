using System.Drawing;
using System.Runtime.CompilerServices;
using SoloUI.Controls;
using SoloUI.Designer;
using SoloUI.Input;

namespace SoloUI.ComponentShowcase.DesignerDemo;

internal sealed partial class DesignerDemoWindow : Window
{
    private readonly DesignCatalog _catalog = new();
    private DesignerSession? _session;

    internal DesignerDemoWindow()
    {
        _catalog.Register(DesignerBadge.DesignInfo, "global::SoloUI.ComponentShowcase.DesignerDemo.DesignerBadge");
        _catalog.RegisterToolboxPreview(DesignerBadge.DesignInfo, DesignerBadge.CreateToolboxPreview);
        _catalog.RegisterToolboxButtonPlacement(DesignerBadge.DesignInfo, "Neutral badge", new SizeF(112, 26));
        _catalog.RegisterEditor(DesignerBadge.CreateEditor);
        _catalog.RegisterExternalResource(ShowcaseArtwork.MainIcon, "global::SoloUI.ComponentShowcase.ShowcaseArtwork.MainIcon");
        _catalog.RegisterExternalResource(ShowcaseArtwork.AlternateIcon, "global::SoloUI.ComponentShowcase.ShowcaseArtwork.AlternateIcon");
        InitializeComponent();
        Shortcuts.Add(new Shortcut(Key.F12, KeyModifiers.None), (_, _) =>
        {
            if (_session is not { IsActive: true })
            {
                var open = DesignerSession.Open(this, _catalog, "SoloUI.ComponentShowcase.DesignerDemo", nameof(DesignerDemoWindow));
                if (!open.IsSuccess) { throw open.Error; }
                _session = open.Value;
                EnableTemplateEvents(_session);
            }
            return default;
        });
    }

    private void EnableTemplateEvents(DesignerSession session, [CallerFilePath] string path = "")
    {
        if (DesignDefinition is { } definition &&
            string.Equals(Path.GetDirectoryName(path), Path.GetDirectoryName(definition.SourcePath), StringComparison.Ordinal))
        {
            session.EnableEventStubs(path);
        }
    }

    private ValueTask ShowMessage(object sender, ActivationEventArgs args)
    {
        if (sender is Button button && Find<Label>("MessageLabel") is { } message)
        {
            message.Text = button.Text;
        }
        return default;
    }

    internal static int Run()
    {
        using var window = new DesignerDemoWindow();
        using var application = new Application();
        var run = application.Run(window);
        if (run.IsSuccess) { return 0; }
        Console.Error.WriteLine(run.Error.Message);
        return 1;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _session?.Dispose(); }
        base.Dispose(disposing);
    }
}
