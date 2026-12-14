using System.Drawing;
using System.Text;
using SoloUI.Input;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private ITerminalLinkHandler? _linkHandler;
    private PointF? _linkPointer;
    private KeyModifiers _linkModifiers;
    private LinkHit? _hoveredLink, _pressedLink;

    /// <summary>Gets or sets the optional handler for Ctrl-clicking visible terminal links and paths.</summary>
    public ITerminalLinkHandler? LinkHandler
    {
        get => _linkHandler;
        set
        {
            VerifyMutable();
            if (ReferenceEquals(value, _linkHandler)) { return; }
            _linkHandler = value;
            _pressedLink = null;
            RefreshHoveredLink();
        }
    }

    internal override void PointerModifiersChanged(PointF position, KeyModifiers modifiers) =>
        UpdateLinkPointer(position, modifiers);

    private void UpdateLinkPointer(PointF? position, KeyModifiers modifiers)
    {
        _linkPointer = position;
        _linkModifiers = modifiers;
        if (modifiers != KeyModifiers.Control) { _pressedLink = null; }
        RefreshHoveredLink();
    }

    private void RefreshHoveredLink()
    {
        var link = _linkPointer is { } point && IsPointerOver
            ? ResolveVisibleLink(new(point.X - WindowOrigin.X, point.Y - WindowOrigin.Y), _linkModifiers)
            : null;
        if (_hoveredLink == link) { return; }
        _hoveredLink = link;
        RefreshPaint();
    }

    private LinkHit? ResolveVisibleLink(PointF point, KeyModifiers modifiers)
    {
        if (_linkHandler is not { } handler || modifiers != KeyModifiers.Control || !GridBounds.Contains(point) ||
            CanReportMouseAt(point, modifiers))
        {
            return null;
        }

        int column = ColumnAt(point.X);
        if (_heldGrid is { } held)
        {
            int visible = RowAt(point.Y, held.Position.IntoRow);
            if ((uint)visible >= (uint)held.Rows.Length) { return null; }
            var row = held.Rows[visible];
            return HitLink(handler, row.Cells, column, held.FirstRow + visible, row.FromWrapped, row.Wrapped);
        }

        var position = ReadPosition(CellHeight);
        int index = VisibleTimelineStart(position) + RowAt(point.Y, position.IntoRow);
        if ((uint)index >= (uint)_screen.TimelineLength) { return null; }
        var live = _screen.TimelineRow(index);
        var cells = live.Cells.AsSpan(0, Math.Min(live.Cells.Length, _screen.Columns));
        return HitLink(handler, cells, Math.Min(column, live.Used), TimelineBase + index, ContinuesWrapped(index), live.Wrapped);
    }

    private bool ContinuesWrapped(int index) => index > 0 && _screen.TimelineRow(index - 1).Wrapped;

    private LinkHit? HitLink(ITerminalLinkHandler handler, ReadOnlySpan<TerminalCell> cells, int column,
        long row, bool fromWrapped, bool wrapped)
    {
        var simple = HitToken(handler, cells, column, row, fromWrapped, wrapped);
        return simple ?? (handler is ITerminalOutputFileLinkHandler contextual ? HitOutputFile(contextual, row, column) : null);
    }

    private static LinkHit? HitToken(ITerminalLinkHandler handler, ReadOnlySpan<TerminalCell> cells, int column, long row,
        bool fromWrapped, bool wrapped)
    {
        if ((uint)column >= (uint)cells.Length || !IsTokenCell(cells[column])) { return null; }
        int start = column, end = column + 1;
        while (start > 0 && IsTokenCell(cells[start - 1])) { start--; }
        while (end < cells.Length && IsTokenCell(cells[end])) { end++; }
        if (start == 0 && fromWrapped || end == cells.Length && wrapped) { return null; }

        var text = new StringBuilder(end - start);
        for (int index = start; index < end; index++)
        {
            var cell = cells[index];
            if (cell.Link is not null || (cell.Style.Effects & CellEffects.Hidden) != 0) { return null; }
            if (!cell.Continuation) { _ = text.Append(cell.Text); }
        }

        string token = text.ToString();
        if (token.Length == 0 || token[0] is '(' or '[' or '{' or '<' || token[^1] is ')' or ']' or '}' or '>' or ',' or ';')
        {
            return null;
        }
        if (Uri.TryCreate(token, UriKind.Absolute, out var url) && url.Scheme is "http" or "https" && url.Host.Length != 0)
        {
            return new(row, row, start, end, url, url.AbsoluteUri);
        }

        if (handler is ITerminalOutputFileLinkHandler || !LooksLikePath(token) ||
            handler.ResolveFile(token) is not { IsAbsoluteUri: true, IsFile: true, IsUnc: false } file)
        {
            return null;
        }
        return new(row, row, start, end, file, file.AbsoluteUri);
    }

    private static bool LooksLikePath(string token, bool quoted = false) =>
        !token.Contains("://", StringComparison.Ordinal) && token.IndexOfAny(['<', '>']) < 0 &&
        (quoted || token.IndexOfAny(['"', '\'']) < 0) &&
        (token.Contains('/', StringComparison.Ordinal) || token.Contains('\\', StringComparison.Ordinal) ||
            token.LastIndexOf('.') is var dot && dot > 0 && dot < token.Length - 1);

    private static bool IsTokenCell(TerminalCell cell) => cell.Continuation || !string.IsNullOrWhiteSpace(cell.Text);

    private LinkHit HoverForRow(long row) => _hoveredLink is { } link && row >= link.FirstRow && row <= link.LastRow
        ? link with { Start = row == link.FirstRow ? link.Start : 0, End = row == link.LastRow ? link.End : int.MaxValue }
        : default;

    private readonly record struct LinkHit(long FirstRow, long LastRow, int Start, int End, Uri Uri, string Identity,
        TerminalFileTarget? File = null)
    {
        internal bool Underlines(TerminalCell cell, int column) => cell.Link is not null || column >= Start && column < End;
    }
}
