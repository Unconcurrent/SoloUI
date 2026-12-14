namespace SoloUI.Platform.MacOS;

internal abstract partial class MacSurface
{
    private MacAccessibility? _accessibility;

    internal MacAccessibility? Accessibility => _disposed || Events is not WindowHost { IsRetiring: false } host
        ? null : _accessibility ??= new(this, host);

    internal bool IsAccessibilityBlocked => TopLevel is MacWindow { IsModalBlocked: true } ||
        Platform.IsPanelBlocking(this) || Events is WindowHost { IsRouteSuspended: true };

    internal void RefreshAccessibility() => _accessibility?.QueueRefresh();

    internal bool CanInvokeAccessibilityAction(Control recipient) =>
        !_disposed && Events is WindowHost { IsRetiring: false } host && recipient.Surface?.Host == host &&
        !IsAccessibilityBlocked &&
        host.Root.Router.CanBeginNativeAction(recipient);

    internal ValueTask<bool> InvokeAccessibilityAction(Control recipient, Func<ValueTask<bool>> action)
    {
        if (!CanInvokeAccessibilityAction(recipient) || Events is not WindowHost host) { return new(false); }
        var origin = Platform.RememberInput(this);
        try { return host.Application.RouteNativeAction(host, origin, action); }
        finally
        {
            host.Root.Router.ExpireNativeAction(origin);
            Platform.RetireAccessibilityOrigin(this, origin);
        }
    }
}
