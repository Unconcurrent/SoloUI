namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsPlatform
{
    internal void RetireAccessibilityProvider(nint provider) => RetireAccessibility(() =>
    {
        try
        {
            int result = WindowsAutomationCom.Disconnect(provider);
            if (result < 0) { RecordCallbackFailure(WindowsCom.Error("UiaDisconnectProvider", result)); }
        }
        finally { _ = WindowsAutomationCom.Drop(provider); }
    });

    internal void RetireAccessibilityHost(WindowsAccessibility server) => RetireAccessibility(server.ReleaseHostProvider);

    private void RetireAccessibility(Action release)
    {
        // Outbound COM cleanup runs after input-synchronous callbacks. Shutdown settles the same owed operation.
        _operations.Enqueue(new AccessibilityRetirement(release));
        Wake();
    }

    private sealed class AccessibilityRetirement(Action release) : NativeOperation
    {
        private Action? _release = release;
        internal override void Run() => Finish();
        internal override void CancelPending() => Finish();
        internal override void CancelActive() => Finish();

        private void Finish()
        {
            var owed = _release;
            _release = null;
            owed?.Invoke();
        }
    }
}

internal abstract partial class WindowsSurface
{
    internal void RetireAccessibilityProvider(nint provider) => Platform.RetireAccessibilityProvider(provider);
    internal void RetireAccessibilityHost(WindowsAccessibility server) => Platform.RetireAccessibilityHost(server);
}
