using SoloUI.Controls;
using SoloUI.Drawing;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private ImageSourceRow? _imageSourceRow;

    private bool TryAddImageSourceRow(object owner, DesignMember member, IDesignContent entry, StackPanel section)
    {
        if (owner is not Image image || !ReferenceEquals(member, Image.SourceDesignMember)) { return false; }
        _imageSourceRow = new(this, image, entry, section);
        return true;
    }

    private bool IsCurrentImageSourceOwner(Image image, int attachment) =>
        IsActive && ReferenceEquals(_original.Host, _showing) && !_showing.IsRetiring &&
        image.Attachment == attachment && !image.IsDisposingOrDisposed && IsLiveAuthoringOwner(image);

    private ImageSourceState ReadImageSource(Image image) =>
        new(image.Source, _document.Relationship(image, Image.SourceDesignMember));

    private string? ImageSourceProblem(Bitmap? bitmap) => bitmap switch
    {
        null => null,
        { IsDisposed: true } => "That bitmap has been disposed. Choose another source.",
        _ => PartialWriter.BitmapReferenceProblem(_document, _catalog, bitmap),
    };

    private bool EditImageSource(Image image, IDesignContent entry, Control row, StackPanel section,
        Bitmap? bitmap, int attachment, Action<string> showError)
    {
        if (!IsInspectorControlCurrent(image, row, section)) { return false; }
        try
        {
            var before = ReadImageSource(image);
            var after = new ImageSourceState(bitmap, new(image, Image.SourceDesignMember, bitmap));
            if (before != after)
            {
                AssignImageSource(image, entry, attachment, before, after);
                if (!IsInspectorControlCurrent(image, row, section)) { return false; }
                _document.RestoreContent(image, Image.SourceDesignMember, after.Recorded);
                RecordEdit(session => session.ReplayImageSource(image, entry, attachment, after, before),
                    session => session.ReplayImageSource(image, entry, attachment, before, after));
            }
            showError(string.Empty);
            return true;
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            if (IsInspectorControlCurrent(image, row, section)) { showError(failure.Message); }
            return false;
        }
    }

    private void ReplayImageSource(Image image, IDesignContent entry, int attachment, ImageSourceState expected, ImageSourceState next)
    {
        AssignImageSource(image, entry, attachment, expected, next);
        _document.RestoreContent(image, Image.SourceDesignMember, next.Recorded);
    }

    private void AssignImageSource(Image image, IDesignContent entry, int attachment, ImageSourceState expected, ImageSourceState next)
    {
        VerifyImageSourceOwner(image, attachment);
        if (ReadImageSource(image) != expected)
        {
            throw new StaleHistoryException("The source changed outside this edit.");
        }
        VerifyImageSourceTargets(next);
        if (!ReferenceEquals(image.Source, next.Live)) { entry.Assign(image, next.Live); }

        VerifyImageSourceOwner(image, attachment);
        if (ReadImageSource(image) != expected with { Live = next.Live })
        {
            throw new StaleHistoryException("The source changed while applying this edit.");
        }
        VerifyImageSourceTargets(next);
    }

    private void VerifyImageSourceOwner(Image image, int attachment)
    {
        if (!IsCurrentImageSourceOwner(image, attachment)) { throw new StaleHistoryException(_retiredObjectMessage); }
    }

    private void VerifyImageSourceTargets(ImageSourceState source)
    {
        if (source.Live is { IsDisposed: true })
        {
            throw new StaleHistoryException("That bitmap has been disposed. Choose another source.");
        }
        if (ImageSourceProblem(source.Recorded?.Value as Bitmap) is { } problem)
        {
            throw new StaleHistoryException(problem);
        }
    }

    private readonly record struct ImageSourceState(Bitmap? Live, DesignContentRelation? Recorded);
}
