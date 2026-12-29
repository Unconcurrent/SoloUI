using SoloUI;
using SoloUI.Controls;
using SoloUI.Drawing;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private readonly Label _previewInfo = Caption("Preview");
    private readonly Image _media = new() { Sizing = ImageSizing.Fit };
    private readonly ScrollView _canvas = new() { Dock = Edges.Fill };
    private readonly TextBox _destination = new() { Dock = Edges.Fill, Placeholder = "New name or destination path" };
    private FilePreviewSnapshot? _preview;
    private int _part;
    private Button _zoom = null!, _earlier = null!, _later = null!;

    private Panel BuildPreview()
    {
        _canvas.Content = _media;
        _earlier = Tool("Previous page", "chevron-left", "Read the preceding page.", () => PageBy(-1));
        _later = Tool("Next page", "chevron-right", "Read the next page.", () => PageBy(1));
        _zoom = ActionButton("Zoom", 78, () =>
        {
            _zoom.Text = _zoom.Text == "Zoom" ? "Fit" : "Zoom";
            SizePage();
            return Task.CompletedTask;
        });
        _zoom.ToolTipText = "Switch between fitting the full page and scrolling at actual size.";
        ResetPreview();
        return new Panel
        {
            Padding = new(6),
            Controls = [Bar(_zoom, _later, _earlier, _previewInfo), _canvas, _filePreview]
        };
    }

    private void SizePage()
    {
        if (_media.Source is not { } bitmap) return;
        bool enlarged = _zoom.Text == "Fit";
        _canvas.HorizontalScroll = _canvas.VerticalScroll = enlarged ? ScrollMode.Auto : ScrollMode.Disabled;
        _media.Size = enlarged ? new(bitmap.Width, bitmap.Height) : default;
    }

    private void ResetPreview()
    {
        _preview = null;
        _part = 0;
        _previewInfo.Text = "Preview";
        _canvas.Visible = _zoom.Visible = _earlier.Enabled = _later.Enabled = false;
        _filePreview.Visible = true;
        _filePreview.ShowLineNumbers = true;
        _filePreview.WordWrap = false;
        _filePreview.Text = "";
        var old = _media.Source;
        _media.Source = null;
        old?.Dispose();
    }

    private async Task PageBy(int delta)
    {
        if (_preview == null) return;
        var previous = _preview;
        int page = _part + delta;
        int version = ++_previewRequest;
        var staged = SelectedFileNode is { } node ? _fileEntries.GetValueOrDefault(node)?.Staged : null;
        var file = previous.Pdf ? previous : staged == null ? await _session.ReadFile(previous.Path, page) :
            await BrowserSession.ReadImport(staged, page);
        if (_previewRequest == version) await ShowFilePreview(file, page, version);
    }

    private async Task ShowFilePreview(FilePreviewSnapshot file, int page, int version)
    {
        int count;
        if (file.Media is { } bytes)
        {
            var rendered = await Task.Run(() => file.Pdf ? PdfPage.Render(bytes, page) : DecodeImage(bytes));
            if (version != _previewRequest) { rendered.Image.Dispose(); return; }
            count = rendered.Count;
            var old = _media.Source;
            _media.Source = rendered.Image;
            old?.Dispose();
            _filePreview.Visible = false;
            _canvas.Visible = _zoom.Visible = true;
            _canvas.ScrollOffset = default;
            SizePage();
        }
        else
        {
            count = Math.Max(1, (int)Math.Ceiling(file.Length / 65536d));
            _filePreview.Text = file.Content;
        }
        _preview = file;
        _part = page;
        _earlier.Enabled = page > 0;
        _later.Enabled = page + 1 < count;
        string format = file.Pdf ? "PDF" : file.Media != null ? "Image" : file.IsText ? "UTF-8" : "Hex";
        _previewInfo.Text = $"{format}   {page + 1} of {count}   {file.Length:N0} bytes";
        _previewInfo.ToolTipText = file.Path;
    }

    private static PdfPage DecodeImage(byte[] bytes)
    {
        var decoded = Bitmap.Decode(bytes);
        if (!decoded.IsSuccess) throw new IOException(decoded.Error.Message, decoded.Error);
        return new(decoded.Value, 1);
    }

    private Panel FileCommands()
    {
        _fileNewFolder = ActionButton("New folder", 110, () => ChangeFile(true));
        _fileMove = ActionButton("Move or rename", 141, () => ChangeFile(false));
        _fileDelete = ActionButton("Delete entry", 130, DeleteFile, style: ButtonStyle.Destructive);
        _fileParent = Tool("Parent directory", "arrow-up", "Browse the containing directory.", () =>
            NavigateFileSystemAsync(ParentPath(_fileCurrentPath), true, _fileCurrentPath, _linkedFiles), Edges.Left);
        return Bar(_fileNewFolder, _fileMove, _fileDelete, _fileParent, _destination);
    }

    private static string ParentPath(string path) => path[..Math.Max(1, path.LastIndexOf('/'))];

    private async Task ChangeFile(bool folder)
    {
        if (_linkedFiles != null) { SetStatus("Return to the stored-files root before changing files."); return; }
        var source = SelectedFileNode is { } node ? _fileEntries.GetValueOrDefault(node) : null;
        var destination = _destination.Text.Trim();
        if (destination.Length == 0) { SetStatus("Enter a name or destination path."); _destination.Focus(); return; }
        string basePath = folder && source?.IsDirectory == true ? source.Path : _fileCurrentPath;
        if (!destination.StartsWith('/')) destination = basePath.TrimEnd('/') + "/" + destination;
        if (!folder && source == null) { SetStatus("Select the entry to move."); return; }
        if (!folder && source?.Staged != null) { SetStatus("Commit this file before moving it."); return; }
        var action = folder ? FileAction.NewDirectory : source!.IsDirectory ? FileAction.MoveDirectory : FileAction.MoveFile;
        await _session.ChangeFile(action, source?.Path ?? "", destination);
        _destination.Text = "";
        if (!folder)
        {
            RelocateFile(source!.Path, destination);
            if (source.IsDirectory) await RefreshImports();
            await Reload();
        }
        await NavigateFileSystemAsync(ParentPath(destination), false, destination);
    }

    private Task DeleteFile()
    {
        if (SelectedFileNode is not { } node || !_fileEntries.TryGetValue(node, out var source))
        {
            SetStatus("Select a stored entry or staged import before deleting.");
            return Task.CompletedTask;
        }
        if (source.Staged != null)
            return Confirm($"Discard pending import of {source.Path}?", async () =>
            {
                _imports.Remove(source.Staged);
                UpdatePending();
                await NavigateFileSystemAsync(_fileCurrentPath, false);
            });
        return Confirm($"Delete {source.Path} from this database?", async () =>
        {
            await _session.ChangeFile(source.IsDirectory ? FileAction.DeleteDirectory : FileAction.DeleteFile, source.Path, "");
            await NavigateFileSystemAsync(_fileCurrentPath, false);
        });
    }
}
