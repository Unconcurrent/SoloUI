namespace SoloUI;

public abstract partial class Control
{
    private PresentationLink? _presentationSource;
    private List<PresentationLink>? _presenters;

    /// <summary>Refreshes this visual presentation when its semantic source changes.</summary>
    /// <param name="source">The source of the actual values and operation.</param>
    /// <returns>A link that either control's disposal releases. Dispose it earlier to break the link.</returns>
    protected IDisposable BindPresentation(Control source)
    {
        ArgumentNullException.ThrowIfNull(source);
        VerifyMutable();
        source.VerifyMutable();
        if (_presentationSource is not null)
        {
            throw new InvalidOperationException("The control already presents a source.");
        }

        for (Control? current = source; current is not null; current = current._presentationSource?.Source)
        {
            if (ReferenceEquals(current, this))
            {
                throw new InvalidOperationException("A presentation cannot depend on itself.");
            }
        }

        var link = new PresentationLink(source, this);
        (source._presenters ??= []).Add(link);
        _presentationSource = link;
        Invalidate(Affects.Measure | Affects.Paint);
        return link;
    }

    private void InvalidatePresenters(Affects affects)
    {
        if (_presenters is not { } presenters)
        {
            return;
        }

        const Affects layout = Affects.Measure | Affects.Inherited;
        var presentation = (affects & layout) != 0 ? Affects.Measure | Affects.Paint : Affects.Paint;
        foreach (var link in presenters)
        {
            link.Presenter.Invalidate(presentation);
        }
    }

    private void ReleasePresentations()
    {
        _presentationSource?.Dispose();
        while (_presenters is { Count: > 0 } presenters)
        {
            presenters[^1].Dispose();
        }
    }

    private sealed class PresentationLink(Control source, Control presenter) : IDisposable
    {
        internal Control Source { get; } = source;

        internal Control Presenter { get; } = presenter;

        public void Dispose()
        {
            Presenter.VerifyOwnerThread();
            if (Presenter._presentationSource != this)
            {
                return;
            }

            Presenter._presentationSource = null;
            Source._presenters?.Remove(this);
            if (!Presenter.IsDisposingOrDisposed)
            {
                Presenter.Invalidate(Affects.Measure | Affects.Paint);
            }
        }
    }
}
