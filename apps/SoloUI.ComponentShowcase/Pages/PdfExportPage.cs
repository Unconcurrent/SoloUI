using System.Globalization;
using SoloUI.Controls;
using SoloUI.Export;
using SoloUI.Text;

namespace SoloUI.ComponentShowcase.Pages;

internal static class PdfExportPage
{
    private static readonly Font _headerFont = new("Inter", 13, weight: 700);

    public static Control Create()
    {
        Dispatch[] dispatches = CreateDispatches();
        var paper = new ComboBox { Name = "DispatchPaper", Items = ["A4", "US Letter"], SelectedIndex = 0 };
        var save = new Button { Name = "SaveDispatchPdf", Text = "Save PDF" };
        var status = new Label { Name = "DispatchSaveStatus", Wrapping = TextWrapping.Wrap };
        var settings = new StackPanel
        {
            Dock = Edges.Top,
            Padding = new(16, 12, 16, 0),
            Spacing = 6,
            Controls =
            [
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    Controls = [new Label { Text = "Paper", VerticalAlignment = Alignment.Center }, paper, save],
                },
                status,
            ],
        };
        var report = CreateDocument(dispatches);
        report.Root.Padding = new(16);
        var page = new Panel
        {
            Controls = [settings, new ScrollView { Dock = Edges.Fill, HorizontalScroll = ScrollMode.Disabled, Content = report.Root }],
        };
        save.Click += async (_, _) =>
        {
            if (page.Window is not { } window || Application.Current is not { } app) { return; }

            PdfPageSize size = paper.SelectedIndex == 1 ? PdfPageSize.Letter : PdfPageSize.A4;
            status.Text = string.Empty;
            var path = await SaveFileDialog.ShowAsync(window, new SaveFileOptions
            {
                SuggestedName = "dispatch-register.pdf",
                Filters = [new("PDF documents", "*.pdf")],
            });
            if (!path.IsSuccess)
            {
                status.Text = path.Error is OperationCanceledException ? "Save canceled." : path.Error.Message;
                return;
            }

            using var bytes = new MemoryStream();
            var options = new PdfOptions(size, Theme: Theme.White, PageNumbers: PdfPageNumbering.PageOfTotal);
            var result = await app.WritePdfAsync(ExportSource.FromFlow(() => CreateDocument(dispatches)), bytes, options);
            if (!result.IsSuccess)
            {
                status.Text = result.Error.Message;
                return;
            }

            try
            {
                await SaveAsync(path.Value, bytes.ToArray());
                status.Text = $"Saved {Path.GetFileName(path.Value)}.";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                status.Text = $"Could not save the PDF. {error.Message}";
            }
        };
        return page;
    }

    private static async Task SaveAsync(string path, byte[] bytes)
    {
        string staged = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var stream = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);
        try
        {
            using (stream)
            {
                await stream.WriteAsync(bytes).ConfigureAwait(false);
            }

            File.Move(staged, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(staged); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private static ExportFlowDocument CreateDocument(Dispatch[] dispatches)
    {
        var title = new Label { Text = "Dispatch register", Font = new("Inter", 24) };
        var summary = new Label
        {
            Text = $"{dispatches.Length} dispatches · {dispatches.Sum(dispatch => dispatch.Units)} units",
            Wrapping = TextWrapping.Wrap,
        };
        var table = new StackPanel { Controls = [CreateRow("Ref.", "Item", "Destination", "Units", header: true)] };
        foreach (var dispatch in dispatches)
        {
            table.Controls.Add(CreateRow(dispatch.Reference, dispatch.Item, dispatch.Destination,
                dispatch.Units.ToString(CultureInfo.InvariantCulture)));
        }

        return new(new StackPanel { Spacing = 8, Controls = [title, summary, table] },
        [
            new(title, KeepWithNext: true),
            new(summary, KeepWithNext: true),
            new(table, ExportFlowBreaks.TableRows, RepeatHeader: true),
        ]);
    }

    private static Grid CreateRow(string reference, string item, string destination, string units, bool header = false) => new()
    {
        Columns = 4,
        Size = new(0, 30),
        Padding = new(6, 0),
        ColumnWidths = [GridLength.Fixed(64), GridLength.Share(), GridLength.Share(), GridLength.Fixed(48)],
        Controls =
        [
            Cell(reference, header), Cell(item, header), Cell(destination, header), Cell(units, header, Alignment.End),
        ],
    };

    private static Label Cell(string text, bool header, Alignment alignment = Alignment.Start) => new()
    {
        Text = text,
        Font = header ? _headerFont : null,
        VerticalTextAlignment = Alignment.Center,
        HorizontalTextAlignment = alignment,
    };

    private static Dispatch[] CreateDispatches()
    {
        (string Item, int Units)[] stock =
        [
            ("Field notebook", 24), ("Desk lamp", 12), ("Packing tape", 40), ("Cable ties", 60),
            ("Storage bin", 16), ("Shipping labels", 80), ("Safety glasses", 30), ("Work gloves", 36),
        ];
        string[] destinations = ["North depot", "East depot", "South depot", "West depot", "Central depot"];
        var dispatches = new Dispatch[stock.Length * destinations.Length];
        int index = 0;
        foreach (string destination in destinations)
        {
            foreach (var (item, units) in stock)
            {
                dispatches[index] = new($"D-{index + 1:D3}", item, destination, units);
                index++;
            }
        }

        return dispatches;
    }

    private readonly record struct Dispatch(string Reference, string Item, string Destination, int Units);
}
