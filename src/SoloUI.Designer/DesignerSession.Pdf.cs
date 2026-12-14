using System.Drawing;
using SoloUI.Export;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private async ValueTask ShowPdfExportAsync()
    {
        Control? selected = _selected is Control control && control != _original && _document.IsIncluded(control) ? control : null;
        var window = CapturePdfDesign(_original);
        var selection = selected is null ? null : CapturePdfDesign(selected);
        CloseInspectorActions();
        using var export = new DesignerPdfDialog(_showing.Application, window, selection);
        var shown = await export.ShowAsync(_companion);
        if (!shown.IsSuccess && IsActive) { _status.Text = shown.Error.Message; }
    }

    private DesignerPdfRoot CapturePdfDesign(Control control)
    {
        var snapshot = CaptureDesign(control);
        var size = control.Bounds.Size;
        if (control is Window window) { size.Height = Math.Max(0, size.Height - window.ChromeTop); }
        var links = snapshot.Objects.Select(static item => item.Instance).OfType<Controls.LinkLabel>()
            .Where(static link => link.LinkUri is not null).Select(static link => (Source: link, Uri: link.LinkUri)).ToArray();
        var source = ExportSource.FromControl(() => CreatePdfDesignRoot(snapshot, links));
        return new(source, size, control.EffectiveTheme);
    }

    private Control CreatePdfDesignRoot(ClipboardDesign snapshot, (Controls.LinkLabel Source, Uri? Uri)[] links)
    {
        var owned = snapshot.Objects.Select(static item => item.Instance).ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var relation in snapshot.Content)
        {
            if (relation.Member is IDesignContent { Kind: DesignContentKind.Reference } &&
                relation.Value is { } value && !owned.Contains(value))
            {
                throw new InvalidOperationException("A document reference points outside the selected design.");
            }
        }

        var clones = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        try
        {
            PrepareClones(snapshot, clones, checkFactory: true);
            foreach (var link in links) { ((Controls.LinkLabel)clones[link.Source]).LinkUri = link.Uri; }
            return (Control)clones[snapshot.Root];
        }
        catch
        {
            foreach (var clone in clones.Values)
            {
                if (clone is Control { Parent: null, Surface: null } fresh) { fresh.Dispose(); }
            }
            throw;
        }
    }
}

internal sealed record DesignerPdfRoot(ExportSource Source, SizeF AuthoredSize, Theme Theme);
