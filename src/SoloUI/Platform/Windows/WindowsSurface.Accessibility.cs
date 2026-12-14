namespace SoloUI.Platform.Windows;

internal abstract unsafe partial class WindowsSurface
{
    private WindowsAccessibility? _accessibility;
    private bool IsAccessibilityObject(nint objectId) => unchecked((int)objectId) == -25 && Events is WindowHost;

    private nint AccessibilityObject(nuint wParam, nint lParam)
    {
        if (Events is not WindowHost { IsRetiring: false } host) { return 0; }
        _accessibility ??= new(this, host);
        nint provider = _accessibility.Node(host.Root.Root).Export();
        try { return WindowsAutomationCom.UiaReturnRawElementProvider(Handle, wParam, lParam, provider); }
        finally { _ = WindowsAutomationCom.Drop(provider); }
    }

    internal ValueTask<bool> InvokeAccessibilityAction(Control recipient, Func<ValueTask<bool>> action)
    {
        if (Events is not WindowHost { IsRetiring: false } host || recipient.Surface?.Host != host ||
            !host.Root.Router.CanBeginNativeAction(recipient)) { return new(false); }
        var origin = Platform.RecordOrigin(this);
        try { return host.Application.RouteNativeAction(host, origin, action); }
        finally
        {
            host.Root.Router.ExpireNativeAction(origin);
            Platform.RetireOrigin(this, origin);
        }
    }
}
