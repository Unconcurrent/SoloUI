namespace SoloUI.Platform.Wayland;

// Native hover events can continue before the managed route receives an earlier physical drop.
internal sealed class WaylandToolboxOffers<T>(Action<T> retire) where T : class
{
    internal T? Hover { get; private set; }
    internal T? Delivery { get; private set; }

    internal void Enter(T offer)
    {
        Leave();
        Hover = offer;
    }

    internal void Drop(Func<T, bool> queue)
    {
        var hover = Hover;
        if (hover is null) { return; }
        Hover = null;
        bool queued = false;
        try
        {
            if (Delivery is null && queue(hover))
            {
                Delivery = hover;
                queued = true;
            }
        }
        finally
        {
            if (!queued) { retire(hover); }
        }
    }

    internal void Leave()
    {
        var hover = Hover;
        Hover = null;
        if (hover is not null) { retire(hover); }
    }

    internal void FinishDelivery()
    {
        var delivery = Delivery;
        Delivery = null;
        if (delivery is not null) { retire(delivery); }
    }
}
