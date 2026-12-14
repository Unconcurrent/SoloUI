using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

internal interface IWpeWebViewHost : IPlatformSurface
{
    bool IsWebViewHostClosed { get; }
    WpeWebRuntime WebRuntime { get; }
}

[SupportedOSPlatform("linux")]
internal sealed class WpeWebRuntime : IDisposable
{
    private readonly Dictionary<nint, int> _pendingScripts = [];
    private nint _persistentNetwork;

    internal LinuxGlibPoll Poll { get; } = new();

    internal void ScriptStarted(nint web) => _pendingScripts[web] = _pendingScripts.GetValueOrDefault(web) + 1;

    internal void ScriptFinished(nint web)
    {
        int count = _pendingScripts[web] - 1;
        if (count == 0) { _pendingScripts.Remove(web); }
        else { _pendingScripts[web] = count; }
    }

    internal nint CreateNetworkReference(WebViewDataMode mode)
    {
        if (mode == WebViewDataMode.Ephemeral) { return WpeNative.NewEphemeralSession(); }
        if (_persistentNetwork == 0)
        {
            string application = Path.GetFileName(AppDomain.CurrentDomain.FriendlyName);
            string data = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME") ?? string.Empty;
            if (!Path.IsPathFullyQualified(cache))
            {
                cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
            }
            _persistentNetwork = WpeNative.NewPersistentSession(Path.Combine(data, application, "WebView"),
                Path.Combine(cache, application, "WebView"));
        }
        return _persistentNetwork == 0 ? 0 : WpeGObject.Ref(_persistentNetwork);
    }

    public void Dispose()
    {
        try
        {
            RetireNativeScripts();
        }
        finally
        {
            if (_persistentNetwork != 0)
            {
                WpeGObject.Unref(_persistentNetwork);
                _persistentNetwork = 0;
            }
            Poll.Dispose();
        }
    }

    private void RetireNativeScripts()
    {
        if (_pendingScripts.Count == 0) { return; }
        // GTask retains each web view until its callback. Cancellation alone cannot interrupt page JavaScript.
        // This desktop retires after its last window; terminating a process here cannot close a surviving page.
        foreach (nint web in _pendingScripts.Keys.ToArray())
        {
            if (_pendingScripts.ContainsKey(web)) { WpeNative.TerminateWebProcess(web); }
        }
        Poll.DrainUntil(() => _pendingScripts.Count == 0);
    }
}
