using static System.Globalization.CultureInfo;
using System.Text;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    internal TerminalView? NotificationPane() =>
        FocusedPane(FocusedControl) ?? _searchTarget ?? (_tabs.SelectedPage?.Content is { } root ? Panes(root).FirstOrDefault() : null);

    internal void AppendState(StringBuilder text, int window)
    {
        var focused = NotificationPane();
        text.AppendLine(InvariantCulture, $"window={window} active={IsActive} tabs={OwnedTabs.Count()}");
        int index = 0;
        foreach (var tab in OwnedTabs)
        {
            if (text.Length >= 40000) { break; }
            var panes = tab.Content is { } content ? Panes(content).ToArray() : [];
            text.AppendLine(InvariantCulture, $"tab={index++} selected={tab == _tabs.SelectedPage} panes={panes.Length}");
            for (int i = 0; i < panes.Length && text.Length < 40000; i++)
            {
                var pane = panes[i];
                var screen = pane.Screen;
                text.Append(InvariantCulture,
                    $"pane={i} focused={pane == focused} shell={pane.ShellKind} size={pane.Columns}x{pane.Rows} ");
                text.Append(InvariantCulture,
                    $"alternate={screen.IsAlternate} mouse={pane.MouseTrackingMode} history={screen.HistoryCount} ");
                text.AppendLine(InvariantCulture,
                    $"find={pane.FindOverlay?.Visible == true} selection={screen.SelectionEpoch != 0} paused={pane.Paused}");
            }
        }
    }
}
