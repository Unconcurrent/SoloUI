namespace SoloUI;

public abstract partial class Control
{
    [ThreadStatic]
    private static List<SurfaceRoot>? _dirtySelectionSurfaces;

    [ThreadStatic]
    private static List<SurfaceRoot>? _spareSelectionSurfaces;

    internal void InvalidateSelectionOrder()
    {
        InvalidateSelectionOrder(_surface);
        _window?.ActiveDesignSurface?.SelectionBoundaryChanged?.Invoke(this);
    }

    private static void InvalidateSelectionOrder(SurfaceRoot? surface)
    {
        if (surface is null)
        {
            return;
        }

        surface.TextSelection.InvalidateOrder();
        if (surface.Host is not { Native: not null, IsRetiring: false })
        {
            return;
        }

        PublishSelectionWhenReady(surface);
    }

    internal static void PublishSelectionWhenReady(SurfaceRoot surface)
    {
        if (_treeDepth == 0)
        {
            surface.TextSelection.RebuildOrder(surface.Root);
            surface.TextSelection.PublishChange();
        }
        else
        {
            if (_dirtySelectionSurfaces is null)
            {
                _dirtySelectionSurfaces = _spareSelectionSurfaces ?? [];
                _spareSelectionSurfaces = null;
            }
            var pending = _dirtySelectionSurfaces;
            if (!pending.Contains(surface))
            {
                pending.Add(surface);
            }
        }
    }

    private static void PublishSelectionOrderChanges(ref CleanupFailures failures)
    {
        if (_dirtySelectionSurfaces is not { } changed)
        {
            return;
        }

        _dirtySelectionSurfaces = null;
        try
        {
            foreach (var surface in changed)
            {
                if (surface.Host is { Native: not null, IsRetiring: false })
                {
                    surface.TextSelection.RebuildOrder(surface.Root);
                }
            }

            foreach (var surface in changed)
            {
                try
                {
                    surface.TextSelection.PublishChange();
                }
                catch (Exception failure)
                {
                    failures.Add(failure);
                }
            }
        }
        finally
        {
            changed.Clear();
            _spareSelectionSurfaces ??= changed;
        }
    }

}
