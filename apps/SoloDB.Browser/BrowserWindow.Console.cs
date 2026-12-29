using System.Runtime.CompilerServices;
using System.Text.Json;
using SoloUI;
using SoloUI.Controls;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private readonly TreeView _values = new() { Name = "Console", Dock = Edges.Fill, Font = new("JetBrains Mono", 13) };
    private readonly ConditionalWeakTable<TreeNode, Branch> _branches = new();
    private sealed record Branch(JsonElement Value, Model Type, IReadOnlyDictionary<string, Model> Models, int Start = 0, int End = -1);
    private int _run;

    private const int _pageLines = 100;
    private const int _textBlock = 32768;
    private readonly List<ConsoleLine> _transcript = [];
    private readonly List<(int Index, int Offset)> _rawStarts = [];
    private int _rawLength;
    private readonly Label _consolePosition = Caption("No output");
    private readonly Label _rawPosition = Caption("No output");
    private readonly ConditionalWeakTable<TreeNode, string> _copyValues = new();
    private int _linePage, _rawPage;
    private bool _tail = true;

    private Panel OutputPane(bool raw)
    {
        var clear = ActionButton("Clear output", 115, () => { ClearOutput(); return Task.CompletedTask; });
        clear.ToolTipText = "Clear Console and Raw text. Installed trigger handlers stay active.";
        var save = Tool("Save output", "download", "Save all output as text, across every page.", ExportOutput);
        var copy = Tool("Copy value", "copy", "Copy the selected scalar without its type or field label.", CopyScalar);
        copy.Visible = !raw;
        return new Panel
        {
            Controls =
            [
                Bar(clear, save, copy,
                    Tool("Previous", "chevron-left", "View earlier output.", () => Turn(raw, -1), Edges.Left),
                    Tool("Next", "chevron-right", "View later output.", () => Turn(raw, 1), Edges.Left),
                    Tool("Latest", "chevrons-right", "Resume following live output.", () => Turn(raw, 0), Edges.Left),
                    raw ? _rawPosition : _consolePosition),
                raw ? _console : _values
            ]
        };
    }

    private Task CopyScalar()
    {
        if (_values.FocusedNode is { } node && _copyValues.TryGetValue(node, out var value))
        {
            var result = Application.Current!.Clipboard.SetText(value);
            SetStatus(result.IsSuccess ? "Copied the selected value." : result.Error.Message);
        }
        else SetStatus("Expand the result and select a value to copy.");
        return Task.CompletedTask;
    }

    private async Task ExportOutput()
    {
        var file = await SaveFileDialog.ShowAsync(this, new SaveFileOptions { SuggestedName = "console.txt" });
        if (!file.IsSuccess || string.IsNullOrEmpty(file.Value)) return;
        CheckExportPath(file.Value);
        await File.WriteAllLinesAsync(file.Value, _transcript.Select(entry => entry.Text).ToArray());
        SetStatus("Saved console output.");
    }

    private void ClearOutput()
    {
        _session.ClearOutput();
        _transcript.Clear();
        _rawStarts.Clear();
        _rawLength = 0;
        _tail = true;
        _linePage = _rawPage = 0;
        RenderLines();
        RenderText();
    }

    private void DrainOutput() => AppendOutput(_session.DrainOutput(256));
    private void Message(string text) => AppendOutput([new(text)]);

    private void AppendOutput(IReadOnlyList<ConsoleLine> lines)
    {
        if (lines.Count == 0) return;
        int previous = _transcript.Count;
        foreach (var entry in lines)
        {
            int index = _transcript.Count;
            _transcript.Add(entry);
            if (_rawStarts.Count == 0 || index - _rawStarts[^1].Index >= _pageLines ||
                _rawLength + entry.Text.Length + 2 > _textBlock)
            {
                _rawStarts.Add((index, 0));
                _rawLength = 0;
            }
            else _rawLength += Environment.NewLine.Length;
            int offset = 0;
            while (entry.Text.Length - offset > _textBlock)
            {
                offset += _textBlock;
                if (char.IsHighSurrogate(entry.Text[offset - 1])) offset--;
                _rawStarts.Add((index, offset));
            }
            _rawLength += entry.Text.Length - offset;
        }
        if (_tail)
        {
            int page = (_transcript.Count - 1) / _pageLines;
            _rawPage = _rawStarts.Count - 1;
            int start = page == _linePage ? previous : 0;
            _linePage = page;
            RenderLines(start);
            RenderText();
        }
        else ShowOutputPosition();
    }

    private void ShowOutputPosition()
    {
        _consolePosition.Text = _transcript.Count == 0 ? "No output" :
            $"Page {_linePage + 1} of {(_transcript.Count - 1) / _pageLines + 1}  ({_transcript.Count:N0} entries)";
        _rawPosition.Text = _rawStarts.Count == 0 ? "No output" : $"Page {_rawPage + 1} of {_rawStarts.Count}";
    }

    private Task Turn(bool raw, int direction)
    {
        if (_transcript.Count == 0) return Task.CompletedTask;
        _tail = direction == 0;
        if (_tail || !raw)
        {
            int last = (_transcript.Count - 1) / _pageLines;
            _linePage = _tail ? last : Math.Clamp(_linePage + direction, 0, last);
            RenderLines();
        }
        if (_tail || raw)
        {
            _rawPage = _tail ? _rawStarts.Count - 1 : Math.Clamp(_rawPage + direction, 0, _rawStarts.Count - 1);
            RenderText();
        }
        ShowOutputPosition();
        return Task.CompletedTask;
    }

    private void RenderText()
    {
        var text = new System.Text.StringBuilder();
        if (_rawStarts.Count > 0)
        {
            var (first, offset) = _rawStarts[_rawPage];
            var (end, limit) = _rawPage + 1 < _rawStarts.Count ? _rawStarts[_rawPage + 1] : (_transcript.Count, 0);
            for (int i = first; i < end || i == end && limit != 0; i++)
            {
                if (i != first) text.AppendLine();
                var line = _transcript[i].Text;
                int start = i == first ? offset : 0;
                text.Append(line, start, (i == end ? limit : line.Length) - start);
            }
        }
        _console.Text = text.ToString();
        _console.ScrollToEnd();
        ShowOutputPosition();
    }

    private void RenderLines(int start = 0)
    {
        if (start == 0) while (_values.Nodes.Count > 0) _values.Nodes.Remove(_values.Nodes[^1]);
        var first = _linePage * _pageLines;
        for (int i = Math.Max(first, start); i < Math.Min(first + _pageLines, _transcript.Count); i++)
        {
            var line = _transcript[i];
            if (line.Models is not { } models)
            {
                var node = new TreeNode(line.Text[..Math.Min(512, line.Text.Length)].ReplaceLineEndings(" "));
                _copyValues.Add(node, line.Text);
                _values.Nodes.Add(node);
                continue;
            }
            foreach (var value in line.Arguments.EnumerateArray())
            {
                var node = ValueNode("", value, Model.Unknown, models);
                _values.Nodes.Add(node);
                if (node.HasChildren && i == _transcript.Count - 1) _ = _values.ExpandAsync(node).AsTask();
            }
        }
        if (_values.Nodes.Count > 0) _values.ScrollIntoView(_values.IndexOf(_values.Nodes[^1]));
    }

    private ValueTask ExpandResult(object? sender, TreeNodeEventArgs args)
    {
        var node = args.Node;
        if (!_branches.TryGetValue(node, out var branch)) return default;
        var (value, type, models, start, end) = branch;
        if (value.ValueKind == JsonValueKind.Array)
        {
            if (end < 0) end = value.GetArrayLength();
            int step = 1;
            while ((end - start - 1) / step >= 100) step *= 100;
            for (int i = start; i < end; i += step)
            {
                if (step == 1) node.Children.Add(ValueNode($"[{i}] ", value[i], type.Value.At(i), models));
                else
                {
                    var limit = Math.Min(end, i + step);
                    var range = new TreeNode($"Items {i} to {limit - 1}") { HasChildren = true, ChildrenLoaded = false };
                    _branches.Add(range, new(value, type, models, i, limit));
                    node.Children.Add(range);
                }
            }
        }
        else
        {
            foreach (var field in value.EnumerateObject())
            {
                if (field.Name == "$__origin") continue;
                var key = FieldName(field.Name);
                node.Children.Add(ValueNode(key + " = ", field.Value, type.Value.Field(key), models));
            }
        }
        _branches.Remove(node);
        Application.Current?.Dispatcher.Post(() =>
        {
            if (_values.IsDisposed || !node.IsExpanded || node.Children.Count == 0 || _values.IndexOf(node) < 0) return;
            int last = _values.IndexOf(node.Children[Math.Min(3, node.Children.Count - 1)]);
            if (last >= 0) _values.ScrollIntoView(last);
            _values.ScrollIntoView(_values.IndexOf(node));
        });
        return default;
    }

    private TreeNode ValueNode(string prefix, JsonElement value, Model model, IReadOnlyDictionary<string, Model> models)
    {
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("$__origin", out var origin))
            model = models.GetValueOrDefault(origin.GetString()!, Model.Unknown);
        string kind = model == Model.Unknown ? "" : model.Label;
        if (value.ValueKind == JsonValueKind.Array)
        {
            int count = value.GetArrayLength();
            return BranchNode($"{prefix}{kind}[{count}]", count > 0);
        }
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (value.TryGetProperty("$__bigint", out var big))
                return Scalar(big.GetString() ?? "", "bigint");
            if (value.TryGetProperty("$__number", out var exact))
                return Scalar(exact.GetString() ?? "", "number");
            var summary = value.EnumerateObject()
                .Where(pair => pair.Name is not ("Id" or "$__origin") && pair.Value.ValueKind != JsonValueKind.Array)
                .Take(4).Select(pair =>
                {
                    string key = FieldName(pair.Name);
                    return Preview(key, pair.Value, model.Value.Field(key));
                });
            if (value.TryGetProperty("Id", out var id)) summary = summary.Prepend(Preview("Id", id, model.Value.Field("Id")));
            string caption = string.Join("    ", summary.Where(item => item.Length != 0));
            return BranchNode($"{prefix}{kind}  {{ {caption} }}", value.EnumerateObject().Any());
        }
        return value.ValueKind switch
        {
            JsonValueKind.True or JsonValueKind.False => Scalar(value.GetRawText(), "boolean"),
            JsonValueKind.Number => Scalar(value.GetRawText(), "number"),
            JsonValueKind.String => Scalar(value.GetString() ?? "", "string"),
            _ => Scalar("null", "null")
        };

        TreeNode BranchNode(string text, bool expandable)
        {
            var node = new TreeNode(text) { HasChildren = expandable, ChildrenLoaded = !expandable };
            if (expandable) _branches.Add(node, new(value, model, models));
            return node;
        }

        TreeNode Scalar(string raw, string fallback)
        {
            string display = Temporal.TryFormat(model.Value, raw, out var date) ? $"{date}   ({raw})" : raw;
            if (value.ValueKind == JsonValueKind.Null) display = "null";
            var node = new TreeNode(prefix + display.ReplaceLineEndings(" ")) { Detail = kind.Length > 0 ? kind : fallback };
            _copyValues.Add(node, raw);
            return node;
        }
    }

    private static string FieldName(string key) => key.StartsWith("$$", StringComparison.Ordinal) ? key[1..] : key;

    private static string Preview(string key, JsonElement item, Model type)
    {
        if (item.ValueKind == JsonValueKind.Object &&
            !item.TryGetProperty("$__bigint", out var scalar) && !item.TryGetProperty("$__number", out scalar)) return "";
        string raw = item.ValueKind == JsonValueKind.Object ? item.EnumerateObject().First().Value.ToString() : item.GetRawText();
        if (Temporal.TryFormat(type.Value, raw, out var formatted)) raw = formatted;
        return $"{key} = {(raw.Length <= 42 ? raw : raw[..42] + "…")}";
    }
}
