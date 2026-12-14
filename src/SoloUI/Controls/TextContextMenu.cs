using SoloUI.Text;

namespace SoloUI.Controls;

internal sealed class TextContextMenu : ContextMenu
{
    private readonly MenuItem _copy = new(Strings.Copy);
    private readonly MenuItem _cut = new(Strings.Cut);
    private readonly MenuItem _paste = new(Strings.Paste);
    private readonly MenuItem _selectAll = new(Strings.SelectAll);
    private readonly MenuItem _deselectAll = new(Strings.DeselectAll);
    private readonly MenuItem _undo = new(Strings.Undo);

    internal TextContextMenu()
    {
        Controls.Add(_copy);
        Controls.Add(_cut);
        Controls.Add(_paste);
        Controls.Add(_selectAll);
        Controls.Add(_deselectAll);
        Controls.Add(_undo);
        _cut.Click += (_, _) => Invoke(static source => source.GetCapability<IEditTarget>()?.CutAsync());
        _copy.Click += (_, _) => Invoke(static source => source.GetCapability<ICopyTarget>()?.CopyAsync());
        _paste.Click += (_, _) => Invoke(static source => source.GetCapability<IEditTarget>()?.PasteAsync());
        _undo.Click += (_, _) => Invoke(static source => source.GetCapability<IEditTarget>()?.UndoAsync());
        _selectAll.Click += (_, _) =>
        {
            SourceControl?.GetCapability<ICopyTarget>()?.SelectAll();
            return default;
        };
        _deselectAll.Click += (_, _) =>
        {
            if (SourceControl is { Surface: { } surface } source) { surface.TextSelection.DeselectAllFor(source); }
            return default;
        };
    }

    protected override ValueTask OnOpening(ContextMenuOpeningEventArgs e)
    {
        var copy = e.Source.GetCapability<ICopyTarget>();
        var edit = e.Source.GetCapability<IEditTarget>();
        var surface = e.Source.Surface;
        bool clipboard = surface?.Host?.Application.Capabilities.ClipboardText == true;
        _copy.Enabled = clipboard && copy?.CanCopy == true;
        _cut.Enabled = clipboard && edit?.CanCut == true;
        _paste.Enabled = clipboard && edit?.CanPaste == true;
        _selectAll.Enabled = copy is not null;
        _deselectAll.Enabled = surface?.TextSelection.CanDeselectAllFor(e.Source) == true;
        _undo.Enabled = edit?.CanUndo == true;
        return default;
    }

    private async ValueTask Invoke(Func<Control, ValueTask<Result<bool, Exception>>?> operation)
    {
        if (SourceControl is not { Surface.Host: { } host } source || operation(source) is not { } pending)
        {
            return;
        }

        var result = await pending;
        if (!result.IsSuccess)
        {
            await host.Application.ReportBuiltInFailureAsync(source, result.Error);
        }
    }
}
