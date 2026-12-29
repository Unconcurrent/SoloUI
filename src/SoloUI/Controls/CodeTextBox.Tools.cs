using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Controls;

public sealed partial class CodeTextBox
{
    private CancellationTokenSource? _hover;
    private Popup? _hint;
    private Label? _tip;
    private int _hoverAt = -1;
    private Popup? _find;
    private TextBox? _search;
    private TextBox? _replacement;
    private int _searchFrom;

    private void CloseTools(Window window)
    {
        if (_hint != null)
        {
            window.Popups.Remove(_hint);
            _hint.Dispose();
            _hint = null;
            _tip = null;
        }
        if (_find != null)
        {
            window.Popups.Remove(_find);
            _find.Dispose();
            _find = null;
            _search = _replacement = null;
        }
    }

    private void CancelHover()
    {
        _hoverAt = -1;
        var old = _hover;
        _hover = null;
        if (old != null) _ = old.CancelAsync();
        _hint?.Close();
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerMove(PointerEventArgs e)
    {
        var point = e.GetPosition(this);
        int offset = EntryBounds.Contains(point) && Entry.TryHit(point, out var hit, clamp: false) ? hit.Index : -1;
        if (offset != _hoverAt)
        {
            CancelHover();
            if (offset >= 0 && _language is { } provider && _popup?.IsOpen != true && !Editing.HasPreedit)
            {
                _hoverAt = offset;
                _hover = new CancellationTokenSource();
                _ = HoverAsync(provider, offset, _hover);
            }
        }
        return base.OnPointerMove(e);
    }

    private async Task HoverAsync(ICodeLanguageProvider provider, int at, CancellationTokenSource work)
    {
        var token = work.Token;
        try
        {
            await Task.Delay(350, token);
            var problem = _issues.FirstOrDefault(d => at >= d.Start && at <= d.Start + d.Length);
            string? text = problem?.Message;
            if (text == null)
            {
                var snapshot = new CodeRequest(Text, Document.Revision, at, _environment, false)
                { Dark = EffectiveTheme.Background.GetBrightness() < 0.5f };
                var result = await provider.AnalyzeAsync(snapshot, token);
                if (string.IsNullOrEmpty(result.Symbol)) return;
                text = result.Symbol + (result.Documentation == null ? "" : "\n" + result.Documentation);
            }
            if (token.IsCancellationRequested || Window is not { } window || _popup?.IsOpen == true) return;
            var anchor = Entry.CaretBounds(at, TextAffinity.Forward);
            if (!EntryBounds.IntersectsWith(anchor)) return;
            if (_hint == null)
            {
                _tip = new Label { Padding = new(10, 6), Wrapping = TextWrapping.Wrap };
                _hint = new Popup { GrabsInput = false, Controls = [_tip] };
                window.Popups.Add(_hint);
            }
            if (_tip == null) return;
            _tip.Text = text;
            _tip.Font = Font;
            int rows = text.Split('\n').Sum(row => 1 + row.Length / 48);
            _tip.Size = new(472, Math.Min(9, rows) * (Font.Size * 1.5f) + 18);
            _ = _hint.Open(this, anchor, PopupSide.Above, PopupAlignment.Start);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(error); }
        finally
        {
            if (_hover == work) _hover = null;
            work.Dispose();
        }
    }

    private void ShowFind(bool replace)
    {
        if (Window is not { } window) return;
        Request(false);
        if (_find == null)
        {
            _search = new TextBox { Placeholder = "Find", Dock = Edges.Fill };
            _replacement = new TextBox { Placeholder = "Replace with", Dock = Edges.Fill };
            var next = new Button { Text = "Next", Dock = Edges.Right, Size = new(84, 0) };
            var one = new Button { Text = "Replace", Dock = Edges.Right, Size = new(84, 0) };
            var all = new Button { Text = "All", Dock = Edges.Right, Size = new(64, 0) };
            var findLine = new Panel { Size = new(420, 36), Dock = Edges.Top, Controls = [next, _search] };
            var replaceLine = new Panel { Size = new(420, 36), Dock = Edges.Top, Controls = [all, one, _replacement] };
            _find = new Popup { Controls = [findLine, replaceLine] };
            window.Popups.Add(_find);
            next.Click += (_, _) => { FindNext(false); return default; };
            one.Click += (_, _) => { FindNext(false, replace: true); return default; };
            all.Click += (_, _) => { FindNext(false, replace: true, all: true); return default; };
            _search.KeyDown += SearchKey;
            _replacement.KeyDown += SearchKey;
        }
        if (_search == null || _replacement == null) return;
        if (_replacement.Parent is { } line) line.Visible = replace && !ReadOnly;
        _searchFrom = CaretOffset;
        if (Editing.Selection is { } range && range.Anchor != range.Caret)
        {
            _searchFrom = Math.Min(range.Anchor, range.Caret);
            _search.Text = Text.Substring(_searchFrom, Math.Abs(range.Caret - range.Anchor));
        }
        var view = EntryBounds;
        _ = _find.Open(this, new(view.Right - 1, view.Top, 1, 1), PopupSide.Below, PopupAlignment.End);
        _search.Focus();
    }

    private ValueTask SearchKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.NumpadEnter or Key.F3)
        {
            e.Handled = true;
            FindNext((e.Modifiers & KeyModifiers.Shift) != 0, sender == _replacement);
        }
        return default;
    }

    private void FindNext(bool previous, bool replace = false, bool all = false)
    {
        if (_search?.Text is not { Length: > 0 } needle) { ShowFind(replace); return; }
        int from = _find?.IsOpen == true ? _searchFrom : CaretOffset;
        if (_find?.IsOpen != true && previous && Editing.Selection is { } span) from = Math.Min(span.Anchor, span.Caret);
        string text = Text;
        from = Math.Clamp(from, 0, text.Length);
        const StringComparison match = StringComparison.Ordinal;
        int found = previous ? text.AsSpan(0, from).LastIndexOf(needle, match) : text.IndexOf(needle, from, match);
        if (found < 0) found = previous ? text.LastIndexOf(needle, match) : text.IndexOf(needle, match);
        if (found < 0)
        {
            if (_find?.IsOpen == true) _search.ErrorText = "No matches";
            return;
        }
        _search.ErrorText = "";
        _find?.Close();
        if (!Focus()) return;
        if (!replace || ReadOnly) { Editing.SelectRange(found, needle.Length); return; }
        string value = _replacement?.Text ?? "";
        if (all) Editing.ReplaceRange(0, text.Length, text.Replace(needle, value, match), false);
        else Editing.ReplaceRange(found, needle.Length, value, false);
    }
}
