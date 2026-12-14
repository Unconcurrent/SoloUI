using System.Drawing;
using System.Globalization;
using SoloUI.Controls;
using SoloUI.Export;

namespace SoloUI.Designer;

internal sealed class DesignerPdfDialog : IDisposable
{
    private readonly Application _application;
    private readonly DesignerPdfRoot _windowRoot;
    private readonly DesignerPdfRoot? _selection;
    private readonly CancellationTokenSource _retirement = new();
    private readonly Window _dialog;
    private readonly ComboBox _root;
    private readonly ComboBox _paper = Choice("PdfPaper", ["A4", "Letter", "Custom"]);
    private readonly ComboBox _layout = Choice("PdfLayout", ["Reflow", "Fit to page"]);
    private readonly TextBox _width = new() { Name = "PdfPaperWidth", Text = 595.28f.ToString(CultureInfo.CurrentCulture) };
    private readonly TextBox _height = new() { Name = "PdfPaperHeight", Text = 841.89f.ToString(CultureInfo.CurrentCulture) };
    private readonly StackPanel _custom;
    private readonly Label _status = new() { Name = "PdfExportStatus", Wrapping = Text.TextWrapping.Wrap };
    private readonly Button _render = new() { Name = "RenderPdf", Text = "Render PDF" };
    private readonly Button _preview = new() { Name = "PreviewPdf", Text = "Preview", Enabled = false };
    private readonly Button _save = new() { Name = "SavePdf", Text = "Save", Enabled = false };
    private byte[]? _artifact;
    private string? _previewPath;
    private bool _busy;

    internal DesignerPdfDialog(Application application, DesignerPdfRoot window, DesignerPdfRoot? selection)
    {
        _application = application;
        _windowRoot = window;
        _selection = selection;
        _root = Choice("PdfRoot", selection is null ? ["Window design"] : ["Window design", "Selected design"]);
        _custom = new StackPanel
        {
            Spacing = 6,
            Controls = [Field("Width in points", _width), Field("Height in points", _height)],
            Visible = false
        };
        _save.Text = OperatingSystem.IsBrowser() ? "Download" : "Save";
        var close = new Button { Name = "ClosePdfExport", Text = "Close" };
        _dialog = new Window
        {
            Name = "ExportPdfDialog",
            Title = "Export PDF",
            Size = new SizeF(440, 400),
            Padding = new Thickness(14),
            Controls =
            [
                new StackPanel
                {
                    Dock = Edges.Top, Spacing = 8,
                    Controls = [Field("Content", _root), Field("Paper", _paper), _custom, Field("Layout", _layout), _status]
                },
                new StackPanel
                {
                    Dock = Edges.Bottom, Orientation = Orientation.Horizontal, Spacing = 6,
                    Controls = [_render, _preview, _save, close]
                }
            ]
        };
        _root.SelectionChanged += Invalidate;
        _paper.SelectionChanged += Invalidate;
        _layout.SelectionChanged += Invalidate;
        _width.TextChanged += Invalidate;
        _height.TextChanged += Invalidate;
        _render.Click += (_, _) => RenderAsync();
        _preview.Click += (_, _) => DeliverAsync(preview: true);
        _save.Click += (_, _) => DeliverAsync(preview: false);
        close.Click += (_, _) => { _dialog.DialogResult = DialogResult.Cancel; return default; };
    }

    internal ValueTask<Result<DialogResult, PlatformException>> ShowAsync(Window owner) => _dialog.ShowDialogAsync(owner);

    private ValueTask Invalidate(object sender, EventArgs args)
    {
        _custom.Visible = _paper.SelectedIndex == 2;
        _artifact = null;
        _previewPath = null;
        _status.Text = string.Empty;
        UpdateActions();
        return default;
    }

    private async ValueTask RenderAsync()
    {
        if (_busy) { return; }
        var root = _root.SelectedIndex == 1 && _selection is { } selection ? selection : _windowRoot;
        if (ReadOptions(root) is not { } options)
        {
            _status.Text = "Enter a positive width and height, or choose Reflow for content without a settled size.";
            return;
        }

        _artifact = null;
        _previewPath = null;
        _busy = true;
        UpdateActions();
        try
        {
            using var bytes = new MemoryStream();
            var exported = await _application.WritePdfAsync(root.Source, bytes, options, _retirement.Token);
            if (_dialog.Host is null) { return; }
            if (!exported.IsSuccess)
            {
                _status.Text = FormatError(exported.Error);
                return;
            }
            _artifact = bytes.ToArray();
            _status.Text = exported.Value.PageCount == 1 ? "1 page ready" : $"{exported.Value.PageCount} pages ready";
        }
        finally { Finish(); }
    }

    private async ValueTask DeliverAsync(bool preview)
    {
        if (_busy || _artifact is not { } bytes) { return; }
        _busy = true;
        UpdateActions();
        try
        {
            Result<Exception> result;
            if (OperatingSystem.IsBrowser())
            {
                result = Platform.Browser.BrowserServices.PresentPdf(_dialog, "document.pdf", bytes, download: !preview);
            }
            else if (preview)
            {
                result = await ShowDesktopPreviewAsync(bytes);
            }
            else
            {
                result = await SaveDesktopAsync(bytes);
            }
            if (_dialog.Host is not null && !result.IsSuccess && result.Error is not OperationCanceledException)
            {
                _status.Text = result.Error.Message;
            }
        }
        finally { Finish(); }
    }

    private async ValueTask<Result<Exception>> ShowDesktopPreviewAsync(byte[] bytes)
    {
        if (_previewPath is null)
        {
            var prepared = await _application.StagePdfPreviewAsync(bytes, _retirement.Token);
            if (!prepared.IsSuccess) { return new(prepared.Error); }
            _previewPath = prepared.Value;
        }
        return await _application.OpenUrlAsync(new Uri(_previewPath), _retirement.Token);
    }

    private async ValueTask<Result<Exception>> SaveDesktopAsync(byte[] bytes)
    {
        var chosen = await SaveFileDialog.ShowAsync(_dialog, new SaveFileOptions
        {
            Filters = [new("PDF documents", "*.pdf")],
            SuggestedName = "document.pdf"
        });
        if (!chosen.IsSuccess) { return new(chosen.Error); }
        return await WriteAtomicAsync(chosen.Value, bytes, _retirement.Token);
    }

    internal static async ValueTask<Result<Exception>> WriteAtomicAsync(string path, byte[] bytes, CancellationToken cancellation)
    {
        string staged = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(staged, bytes, cancellation);
            cancellation.ThrowIfCancellationRequested();
            File.Move(staged, path, overwrite: true);
            return default;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return new(error);
        }
        finally
        {
            try { File.Delete(staged); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private PdfOptions? ReadOptions(DesignerPdfRoot root)
    {
        PdfPageSize paper = _paper.SelectedIndex == 1 ? PdfPageSize.Letter : PdfPageSize.A4;
        if (_paper.SelectedIndex == 2)
        {
            if (!TryPoints(_width.Text, out float width) || !TryPoints(_height.Text, out float height)) { return null; }
            paper = new(width, height);
        }
        bool fit = _layout.SelectedIndex == 1;
        if (fit && (root.AuthoredSize.Width <= 0 || root.AuthoredSize.Height <= 0)) { return null; }
        return new(paper, Layout: fit ? PdfPageLayout.Fit : PdfPageLayout.Reflow,
            AuthoredSize: fit ? root.AuthoredSize : null, Theme: root.Theme);
    }

    private void Finish()
    {
        _busy = false;
        if (_dialog.Host is not null) { UpdateActions(); }
    }

    private void UpdateActions()
    {
        _root.Enabled = _paper.Enabled = _layout.Enabled = _width.Enabled = _height.Enabled = _render.Enabled = !_busy;
        _preview.Enabled = _save.Enabled = !_busy && _artifact is not null;
    }

    private static bool TryPoints(string value, out float points) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out points) && float.IsFinite(points) && points > 0;

    private static string FormatError(Exception error)
    {
        if (error is not PdfExportException pdf) { return error.Message; }
        string message = pdf.Kind == PdfExportErrorKind.InvalidSource && pdf.InnerException is { } cause ? cause.Message : pdf.Message;
        return pdf is { PageNumber: { } page, ControlName: { } owner } ? $"Page {page}, {owner}. {message}" : message;
    }

    private static ComboBox Choice(string name, IReadOnlyList<string> items) => new()
    {
        Name = name,
        Editable = false,
        Items = items,
        SelectedIndex = 0
    };

    private static StackPanel Field(string label, Control field) =>
        new() { Spacing = 3, Controls = [new Label { Text = label }, field] };

    public void Dispose()
    {
        _retirement.Cancel();
        _dialog.Dispose();
        _retirement.Dispose();
    }
}
