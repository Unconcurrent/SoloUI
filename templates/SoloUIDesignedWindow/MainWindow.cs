//-:cnd:noEmit
using SoloUI;
#if DEBUG
using System.Runtime.CompilerServices;
using SoloUI.Designer;
using SoloUI.Input;
#endif

namespace SoloUIDesignedWindow;

internal sealed partial class MainWindow : Window
{
    internal MainWindow()
    {
        InitializeComponent();
#if DEBUG
        Shortcuts.Add(new Shortcut(Key.F12, KeyModifiers.None), (_, _) =>
        {
            if (_designer is not { IsActive: true }) { OpenDesigner(); }
            return default;
        });
#endif
    }

#if DEBUG
    private DesignerSession? _designer;

    private void OpenDesigner([CallerFilePath] string path = "")
    {
        var opened = DesignerSession.Open(this, new DesignCatalog(), "SoloUIDesignedWindow", nameof(MainWindow));
        if (!opened.IsSuccess) { throw opened.Error; }
        _designer = opened.Value;
        _designer.EnableEventStubs(path);
    }
#endif
}
//+:cnd:noEmit
