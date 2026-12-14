namespace SoloUI.Controls.Terminal;

internal sealed partial class TerminalScreen
{
    internal (TerminalPoint First, TerminalPoint Last)? Find(string query, int fromRow)
    {
        if (string.IsNullOrEmpty(query)) { return null; }
        var scan = new TerminalFindScan(this, query, default, overlap: true);
        while (!scan.Step(384)) { }
        if (scan.Count == 0) { return null; }
        int after = scan.IndexAtOrAfter(new(fromRow + 1, 0));
        int row = scan.MatchAt(after == 0 ? scan.Count - 1 : after - 1).First.Row;
        var match = scan.MatchAt(scan.IndexAtOrAfter(new(row, 0)));
        return (match.First, match.Last);
    }
}
