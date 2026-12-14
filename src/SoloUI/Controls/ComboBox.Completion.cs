using OneFont;
using SoloUI.Text;

namespace SoloUI.Controls;

public partial class ComboBox
{
    private EditableCompletion? _completion;

    private EditableCompletion? ReadActiveCompletion() =>
        ReadSelectedCompletion() is { } completion && ReferenceEquals(completion.Items, _items)
            ? completion : null;

    private EditableCompletion? ReadSelectedCompletion() =>
        Editable && _completion is { } completion && completion.Revision == Document.Revision &&
        Editing.OwnsSelection(completion) ? completion : null;

    private void WithdrawStaleCompletion()
    {
        if (_completion is not { } completion || ReferenceEquals(completion.Items, _items)) { return; }
        bool selected = ReadSelectedCompletion() is not null;
        _completion = null;
        if (selected) { Text = Text[..completion.PrefixLength]; }
    }

    private Edit.InsertionCompletion? CompleteEditableInsertion(int start, int end, ReadOnlySpan<char> text)
    {
        if (!Editable || _editorAbandoned || text.IsEmpty || HasNonInlineText(text) ||
            end != Document.Length || start != end && start != 0 && ReadActiveCompletion()?.PrefixLength != start)
        {
            return null;
        }

        string prefix;
        using (var draft = Document.Read()) { prefix = string.Concat(draft.Span[..start], text); }
        var items = _items;
        if (FindCompletion(items, prefix) is not int index || items[index].Length == prefix.Length) { return null; }
        string suffix = items[index][prefix.Length..];
        if (HasNonInlineText(suffix) || !IsCompletionBoundary(prefix, suffix)) { return null; }

        var selection = new EditableCompletion(items, prefix.Length, index);
        return new(suffix, selection, () =>
        {
            selection.Revision = Document.Revision;
            _completion = selection;
        });
    }

    private static bool HasNonInlineText(ReadOnlySpan<char> text) =>
        text.ContainsAnyInRange('\0', '\u001f') || HardLineBreak.Contains(text);

    private static int? FindCompletion(IReadOnlyList<string> items, string prefix)
    {
        int? insensitive = null;
        for (int index = 0; index < items.Count; index++)
        {
            var item = items[index];
            if (item.StartsWith(prefix, StringComparison.Ordinal)) { return index; }
            if (insensitive is null && item.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { insensitive = index; }
        }
        return insensitive;
    }

    private static bool IsCompletionBoundary(string prefix, string suffix)
    {
        ReadOnlySpan<char> text = string.Concat(prefix, suffix);
        int offset = 0;
        while (offset < prefix.Length) { offset += TextSegmentation.GetGraphemeLength(text[offset..]); }
        return offset == prefix.Length;
    }

    private sealed record EditableCompletion(IReadOnlyList<string> Items, int PrefixLength, int Index)
    {
        internal long Revision { get; set; }
    }
}
