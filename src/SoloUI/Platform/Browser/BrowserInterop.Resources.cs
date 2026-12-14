using System.Runtime.InteropServices.JavaScript;

namespace SoloUI.Platform.Browser;

internal static partial class BrowserInterop
{
    [JSImport("webResourceOrigin", "soloui-browser")]
    internal static partial string WebResourceOrigin();

    internal static Dictionary<int, IWebViewSite> ResourceSites { get; } = [];
    private static readonly Dictionary<int, ResourceRequest> _resourceRequests = [];

    internal static void RetireWebResources(int view)
    {
        if (!ResourceSites.Remove(view)) { return; }
        foreach (var pair in _resourceRequests.Where(pair => pair.Value.View == view).ToArray()) { CloseResource(pair.Key); }
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.String>>]
    internal static async Task<string> OpenResource(int view, int id, string url, string method, string range)
    {
        if (ResourceSites.GetValueOrDefault(view)?.Resources is not { } resources) { return "404"; }
        var request = new ResourceRequest(view);
        _resourceRequests.Add(id, request);
        var response = await resources.OpenAsync(url, method, range, request.Lifetime.Token);
        if (!_resourceRequests.ContainsKey(id)) { response.Dispose(); return "499"; }
        request.Response = response;
        var fields = response.Headers().Select(pair => pair.Key + ": " + pair.Value);
        return response.Status.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n" + string.Join("\n", fields);
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    internal static async Task<int> ReadResource(int id)
    {
        if (!_resourceRequests.TryGetValue(id, out var request) || request.Response is not { } response) { return 0; }
        var buffer = request.Buffer ??= new byte[65536];
        return await response.ReadAsync(buffer);
    }

    [JSExport]
    internal static byte[] ResourceChunk(int id, int count)
    {
        if (!_resourceRequests.TryGetValue(id, out var request) || request.Buffer is not { } buffer) { return []; }
        return count == buffer.Length ? buffer : buffer[..count];
    }

    [JSExport]
    internal static void CloseResource(int id)
    {
        if (_resourceRequests.Remove(id, out var request)) { request.Dispose(); }
    }

    private sealed class ResourceRequest(int view) : IDisposable
    {
        internal int View { get; } = view;
        internal CancellationTokenSource Lifetime { get; } = new();
        internal WebResourceResponse? Response { get; set; }
        internal byte[]? Buffer { get; set; }

        public void Dispose()
        {
            Lifetime.Cancel();
            Lifetime.Dispose();
            Response?.Dispose();
        }
    }
}
