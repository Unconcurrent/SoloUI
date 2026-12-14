using System.Net.Http.Headers;

namespace SoloUI.Platform;

internal sealed class WebResourceTable(Action<WebViewResourceError> report) : IDisposable
{
    internal const string Scheme = "soloui-resource";
    internal const string Host = "resource.soloui.invalid";
    internal const string Origin = "https://" + Host;
    private readonly Dictionary<string, Resource> _resources = new(StringComparer.Ordinal);
    private bool _disposed;

    internal bool HasLinks { get { lock (_resources) { return _resources.Count != 0; } } }

    internal WebViewResource Add(Stream? stream, Func<CancellationToken, ValueTask<Stream>>? open,
        string contentType, string? fileName, bool oneTime, long? length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length ?? 0, nameof(length));
        if (!MediaTypeHeaderValue.TryParse(contentType, out var type) || contentType.AsSpan().ContainsAny('\r', '\n'))
        {
            throw new ArgumentException("Provide a valid media type.", nameof(contentType));
        }
        if (fileName is not null && (fileName.Length == 0 || fileName.AsSpan().ContainsAny("/\\\r\n")))
        {
            throw new ArgumentException("Provide a file name without a path.", nameof(fileName));
        }
        string origin = OperatingSystem.IsBrowser() ? Browser.BrowserInterop.WebResourceOrigin()
            : OperatingSystem.IsWindows() ? Origin : Scheme + "://" + Host;
        string url = origin + "/" + Guid.NewGuid().ToString("N");
        lock (_resources)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _resources.Add(url, new(stream, open, type.ToString(), fileName, oneTime, length,
                error => report(new(url, error)), () => Remove(url)));
        }
        return new(this, url);
    }

    // WebView2 and WPE have a document lifetime but no stop callback for a pending factory.
    internal static void RetireDocument(ref CancellationTokenSource? requests)
    {
        var previous = requests;
        requests = null;
        if (previous is null) { return; }
        try { previous.Cancel(); }
        finally { previous.Dispose(); }
    }

    internal void Remove(string url)
    {
        Resource? resource;
        lock (_resources) { _resources.Remove(url, out resource); }
        resource?.Dispose();
    }

    public void Dispose()
    {
        Resource[] entries;
        lock (_resources)
        {
            _disposed = true;
            entries = [.. _resources.Values];
            _resources.Clear();
        }
        var failures = default(CleanupFailures);
        foreach (var resource in entries) { failures.Capture(resource, static entry => entry.Dispose()); }
        failures.ThrowIfAny();
    }

    internal async ValueTask<WebResourceResponse> OpenAsync(string url, string method, string? range, CancellationToken cancellation)
    {
        if (method is not ("GET" or "HEAD")) { return new(405); }
        Resource entry;
        CancellationTokenSource lease;
        lock (_resources)
        {
            if (!_resources.TryGetValue(url, out var found) || found.Consumed) { return new(404); }
            entry = found;
            if (entry.OneTime && method == "GET") { entry.Consumed = true; }
            lease = CancellationTokenSource.CreateLinkedTokenSource(cancellation, entry.Lifetime.Token);
        }
        Stream? input = null;
        try
        {
            var token = lease.Token;
            token.ThrowIfCancellationRequested();
            if (entry.Shared is { } shared) { input = shared; }
            else if (entry.Factory is { } factory)
            {
                input = OperatingSystem.IsBrowser() ? await factory(token) : await Task.Run(async () => await factory(token), token);
            }
            token.ThrowIfCancellationRequested();
            if (input is not { CanRead: true }) { throw new IOException("The resource did not supply a readable stream."); }
            return WebResourceResponse.Create(entry, input, lease, method == "HEAD", range);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            bool cancelled = lease.IsCancellationRequested;
            lease.Dispose();
            if (input is not null && input != entry.Shared) { await input.DisposeAsync(); }
            if (entry.OneTime && method == "GET") { entry.Revoke(); }
            if (cancelled) { return new(499); }
            entry.Report(error);
            return new(error is FileNotFoundException or DirectoryNotFoundException ? 404 : 500);
        }
    }

    internal sealed class Resource(Stream? stream, Func<CancellationToken, ValueTask<Stream>>? factory, string type,
        string? fileName, bool oneTime, long? length, Action<Exception> reportFailure, Action revoke) : IDisposable
    {
        internal Stream? Shared { get; } = stream;
        internal Func<CancellationToken, ValueTask<Stream>>? Factory { get; } = factory;
        internal string Type { get; } = type;
        internal string? FileName { get; } = fileName;
        internal bool OneTime { get; } = oneTime;
        internal long? Length { get; } = length;
        internal Action<Exception> Report { get; } = reportFailure;
        internal Action Revoke { get; } = revoke;
        internal bool Consumed { get; set; }
        internal CancellationTokenSource Lifetime { get; } = new();
        internal SemaphoreSlim Serial { get; } = new(1);

        public void Dispose()
        {
            try { Lifetime.Cancel(); }
            finally
            {
                Lifetime.Dispose();
                Shared?.Dispose();
            }
        }
    }
}
