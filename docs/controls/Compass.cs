using System.Drawing;
using SoloUI;
using SoloUI.Controls;
using SoloUI.Text;

using var app = new Application();
var hint = new Label { Dock = Edges.Bottom };
var editor = new CodeTextBox { Dock = Edges.Fill, Language = new Compass(), ShowLineNumbers = true };
editor.AnalysisChanged += (_, _) =>
{
    hint.Text = editor.Analysis?.Symbol ?? "Enter a direction or press Ctrl+Space";
    return default;
};

using var window = new Window { Title = "Directions", Controls = [hint, editor] };
app.Run(window);

sealed class Compass : ICodeLanguageProvider
{
    private static readonly string[] Directions = ["north", "south", "east", "west"];

    public ValueTask<CodeAnalysis> AnalyzeAsync(CodeRequest request, CancellationToken cancellationToken)
    {
        string text = request.Text;
        int start = request.Caret;
        while (start > 0 && char.IsLetter(text[start - 1])) start--;
        int end = request.Caret;
        while (end < text.Length && char.IsLetter(text[end])) end++;
        string prefix = text[start..request.Caret];
        var styles = new List<TextStyleRange>();
        foreach (System.Text.RegularExpressions.Match word in
                 System.Text.RegularExpressions.Regex.Matches(text, @"\b\p{L}+\b"))
            if (Directions.Contains(word.Value)) styles.Add(new(word.Index, word.Length, color: request.Dark ? Color.Turquoise : Color.Teal));

        return new(new CodeAnalysis
        {
            Colors = styles,
            Symbol = Directions.Contains(text[start..end]) ? "Compass direction" : null,
            Completions = request.Complete ? Directions
                .Where(d => d.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Select(d => new CodeCompletion(d, d, start, end - start)
                {
                    Kind = "direction",
                    Type = "heading",
                    Signature = d,
                    Documentation = $"Move one step {d}."
                }).ToArray() : []
        });
    }
}
