using System.Drawing;
using System.Diagnostics.CodeAnalysis;

namespace SoloUI;

public sealed partial class Application
{
    private CancellationTokenSource? _exportOutputLifetime;

    internal CancellationToken ExportOutputLifetime => (_exportOutputLifetime ??= new()).Token;

    private void StopExportOutput()
    {
        if (_exportOutputLifetime is not { } lifetime) { return; }
        _exportOutputLifetime = null;
        using (lifetime) { lifetime.Cancel(); }
    }

    private static bool IsFreshExportRoot([NotNullWhen(true)] Control? control) =>
        control is { IsDisposed: false, Parent: null } and not Popup &&
        (control is Window window ? window.Host is null : control.Surface is null);

    private T WithExportRoot<T>(Control control, Theme? theme, float scale, Func<WindowFrame, T> capture)
    {
        using (control)
        {
            if (control is Window window)
            {
                window.Size = SizeF.Empty;
                return WithExportWindow(window, theme, scale, capture);
            }
            // The private shell supplies the ordinary surface services and a full content slot.
            using var shell = new Window { Padding = Thickness.Zero, BackColor = Color.Transparent };
            control.Dock = Edges.Fill;
            shell.Controls.Add(control);
            return WithExportWindow(shell, theme, scale, capture);
        }
    }

    private T WithExportWindow<T>(Window window, Theme? theme, float scale, Func<WindowFrame, T> capture)
    {
        window.Theme = theme ?? window.EffectiveTheme;
        var host = new WindowHost(this, window) { ProvisionalScale = scale };
        using var frame = host.Frame;
        window.Host = host;
        try { return capture(frame); }
        finally { window.Host = null; }
    }
}
