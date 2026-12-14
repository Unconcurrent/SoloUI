using System.Runtime.CompilerServices;
using SoloUI.Controls;
using SoloUI.Controls.Terminal;
using SoloUI.Drawing;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private readonly ConditionalWeakTable<TabPage, TabTitle> _titles = new();

    internal void FocusNoticePane(TerminalView pane)
    {
        if (OwningTitlePage(pane) is not { } page) { return; }
        _tabs.Select(page);
        _ = FocusPane(pane);
    }

    internal bool FocusPane(TerminalView? pane)
    {
        if (pane is null || pane.Window != this || !pane.Focus()) { return false; }
        if (_lastTerminal is null) _lastTerminal = new(pane);
        else _lastTerminal.SetTarget(pane);
        pane.AcknowledgeProgramStatus();
        RecordPaneTitleFocus(pane);
        RefreshShortcutHints();
        return true;
    }

    internal void RecordPaneTitleFocus(TerminalView pane)
    {
        if (OwningTitlePage(pane) is { } page && _titles.TryGetValue(page, out var title))
        {
            title.Active = pane;
            RefreshPageTitle(page);
        }
    }

    internal void PaneTitleChanged(TerminalView pane)
    {
        if (OwningTitlePage(pane) is { } page) { RefreshPageTitle(page); }
    }

    internal void PaneActivityChanged(TerminalView pane)
    {
        if (OwningTitlePage(pane) is { } page) { RefreshPageTitle(page); }
    }

    internal void PaneProgramTextChanged(TerminalView pane)
    {
        if (OwningTitlePage(pane) is { } page) { RefreshRunningMarker(page); }
    }

    private static void RefreshRunningMarker(TabPage page)
    {
        bool running = false;
        bool recent = false;
        if (page.Content is { } root)
        {
            foreach (var pane in Panes(root))
            {
                if (!pane.HasRunningCommand) { continue; }
                running = true;
                if (!pane.HasRecentProgramText) { continue; }
                recent = true;
                break;
            }
        }
        page.HeaderWarning = running;
        page.HeaderWarningDimmed = running && !recent;
    }

    private TabPage? OwningTitlePage(TerminalView pane)
    {
        for (Control? owner = pane.Parent; owner is not null; owner = owner.Parent)
        {
            if (owner is TabPage page && OwnsTab(page)) { return page; }
        }
        return null;
    }

    private void RefreshPageTitle(TabPage page, bool added = false)
    {
        if (!_titles.TryGetValue(page, out var title)) { return; }
        if (OwningTitlePage(title.Active) != page && page.Content is { } root)
        {
            title.Active = Panes(root).FirstOrDefault(pane => pane.Visible) ?? title.Active;
        }
        if (title.Initial is { } initial && OwningTitlePage(initial) != page) { title.Initial = null; }
        var pane = title.Active;
        string? remembered = RememberedTabName(pane);
        string caption = remembered ?? AutomaticTabTitle(title);
        if (added || page.Text != caption || title.Remembered != remembered)
        {
            title.Remembered = remembered;
            page.Text = caption;
            RefreshHiddenTitle(page);
            RefreshHeaderTitles();
        }
        var status = pane.ReportedProgramStatus;
        page.Icon = page.Content is { } content && Panes(content).Any(candidate => candidate.IsElevated)
            ? _privilegeIcon : StatusIcon(status?.State);
        page.HeaderProgress = status?.Progress is { } percentage ? percentage / 100f : null;
        RefreshRunningMarker(page);
        if (_tabs.SelectedPage == page) { RefreshSelectedTabChrome(); }
    }

    private static string AutomaticTabTitle(TabTitle title)
    {
        var pane = title.Active;
        bool provisional = ReferenceEquals(title.Initial, pane) && !pane.HasReportedTitle;
        return pane.SessionTitle ?? (provisional ? title.Provisional : null) ?? pane.LaunchTitle ?? "Terminal";
    }

    private void RefreshHeaderTitles()
    {
        var titles = _tabs.Pages.Select(static page => page.Text).Distinct(StringComparer.Ordinal)
            .Select(static title => DescribeTitle(title))
            .OrderBy(static title => title.Lead, StringComparer.Ordinal)
            .ThenBy(static title => title.Context, StringComparer.Ordinal)
            .ThenBy(static title => title.Full, StringComparer.Ordinal).ToArray();
        var labels = new Dictionary<string, string>(titles.Length, StringComparer.Ordinal);
        for (int index = 0; index < titles.Length; index++)
        {
            var (full, lead, context) = titles[index];
            var previous = index > 0 ? titles[index - 1] : default;
            var next = index + 1 < titles.Length ? titles[index + 1] : default;
            bool sameLead = previous.Lead == lead || next.Lead == lead;
            if (sameLead)
            {
                bool sameContext = (previous.Lead != lead || previous.Context == context) &&
                    (next.Lead != lead || next.Context == context);
                var label = sameContext ? full : context;
                var before = previous.Lead == lead ? sameContext ? previous.Full : previous.Context : null;
                var after = next.Lead == lead ? sameContext ? next.Full : next.Context : null;
                labels.Add(full, DistinguishingTitle(label, Math.Max(CommonPrefix(label, before), CommonPrefix(label, after))));
                continue;
            }
            // Adjacent entries cover the longest shared prefix in ordinal order.
            int shared = Math.Max(CommonPrefix(lead, previous.Lead), CommonPrefix(lead, next.Lead));
            labels.Add(full, shared >= 6 && lead.Length > 18 ? DistinguishingTitle(lead, shared) : lead);
        }

        foreach (var page in _tabs.Pages)
        {
            string label = _titles.TryGetValue(page, out var title) && title.Remembered is not null ? page.Text : labels[page.Text];
            page.SetHeaderText(label == page.Text ? null : label);
        }
    }

    private static int CommonPrefix(string title, string? other)
    {
        if (other is null || other == title) { return 0; }
        int length = Math.Min(title.Length, other.Length);
        int prefix = 0;
        while (prefix < length && title[prefix] == other[prefix]) { prefix++; }
        return prefix;
    }

    private static string DistinguishingTitle(string title, int shared)
    {
        int difference = Math.Min(shared, title.Length - 1);
        int start = difference;
        while (start > 0 && difference - start < 8 && char.IsLetterOrDigit(title[start - 1])) { start--; }
        // Keep some context for long words while putting their differing characters near the left edge.
        if (start > 0 && difference - start == 8) { start = Math.Max(0, difference - 3); }
        if (start > 0 && char.IsLowSurrogate(title[start]) && char.IsHighSurrogate(title[start - 1])) { start--; }
        return title[start..].TrimStart();
    }

    private static (string Full, string Lead, string Context) DescribeTitle(string title)
    {
        var path = title.AsSpan().Trim();
        const string elevationPrefix = "Administrator:";
        if (path.StartsWith(elevationPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var elevatedPath = path[elevationPrefix.Length..].TrimStart();
            if (IsWindowsTitlePath(elevatedPath)) { path = elevatedPath; }
        }

        int colon = path.IndexOf(':');
        if (colon > 0 && path[..colon].Contains('@')) { path = path[(colon + 1)..].TrimStart(); }
        bool windows = IsWindowsTitlePath(path);
        if (!windows && !path.StartsWith("/", StringComparison.Ordinal) && !path.StartsWith("~/", StringComparison.Ordinal))
        {
            return (title, title, title);
        }

        path = windows ? path.TrimEnd('/').TrimEnd('\\') : path.TrimEnd('/');
        int separator = windows ? path.LastIndexOfAny('/', '\\') : path.LastIndexOf('/');
        return separator >= 0 && separator + 1 < path.Length
            ? (title, path[(separator + 1)..].ToString(), path.ToString()) : (title, title, title);
    }

    private static bool IsWindowsTitlePath(ReadOnlySpan<char> path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) ||
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '/' or '\\';

    private void RefreshWindowTitle()
    {
        var page = _tabs.SelectedPage;
        string caption = page?.Text ?? "Sologub's Terminal";
        if (page is not null && _titles.TryGetValue(page, out var title) && title.Active.ReportedProgramStatus is { } status)
        {
            Title = status.Progress is { } progress
                ? FormattableString.Invariant($"{caption} ({status.Label}, {progress}%)") : $"{caption} ({status.Label})";
        }
        else { Title = caption; }
    }

    private static Icon? StatusIcon(ProgramState? state) => state switch
    {
        ProgramState.Idle => Lucide.Get("circle"),
        ProgramState.Working => Lucide.Get("loader-circle"),
        ProgramState.Blocked => Lucide.Get("circle-exclamation-point"),
        ProgramState.Done => Lucide.Get("circle-check"),
        ProgramState.Error => Lucide.Get("circle-x"),
        _ => null,
    };

    private sealed class TabTitle(string? provisional, TerminalView initial)
    {
        internal Guid SessionId { get; init; }
        internal string? Provisional { get; } = provisional;
        internal TerminalView? Initial { get; set; } = initial;
        internal TerminalView Active { get; set; } = initial;
        internal string? Remembered { get; set; }
    }
}
