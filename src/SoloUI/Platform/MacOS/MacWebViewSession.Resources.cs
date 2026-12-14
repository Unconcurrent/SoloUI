using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed partial class MacWebViewSession
{
    private readonly Dictionary<nint, CancellationTokenSource> _loads = [];

    internal void StartResource(nint task)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _loads.Add(task, source);
        Send(task, Selector("retain"));
        _site.Application.Boundary.Observe(SupplyAsync(task, source));
    }

    internal void StopResource(nint task)
    {
        // WebKit forbids all callbacks on a stopped task, including didFinish.
        if (_loads.Remove(task, out var source)) { source.Cancel(); }
    }

    private async ValueTask SupplyAsync(nint task, CancellationTokenSource source)
    {
        var token = source.Token;
        try
        {
            nint request = Get(task, Selector("request"));
            nint url = Get(request, Selector("URL"));
            string address = Text(Get(url, Selector("absoluteString"))) ?? string.Empty;
            string method = Text(Get(request, Selector("HTTPMethod"))) ?? string.Empty;
            string? range;
            using (var field = new MacString("Range"))
            {
                range = Text(Get(request, Selector("valueForHTTPHeaderField:"), field.Handle));
            }
            var page = Text(Get(Get(_webView, Selector("URL")), Selector("absoluteString")));
            using var response = page is null or "about:blank" && _site.Resources is { } table
                ? await table.OpenAsync(address, method, range, token) : new WebResourceResponse(404);
            if (token.IsCancellationRequested) { return; }
            SendResponse(task, url, response);
            if (response.HasBody)
            {
                var bytes = new byte[65536];
                while (!token.IsCancellationRequested)
                {
                    int count = await Task.Run(async () => await response.ReadAsync(bytes), token);
                    if (count == 0 || token.IsCancellationRequested) { break; }
                    SendBytes(task, bytes, count);
                }
            }
            if (!token.IsCancellationRequested) { Send(task, Selector("didFinish")); }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested)
            {
                using var pool = new MacAutoreleasePool();
                using var domain = new MacString("NSURLErrorDomain");
                var failure = Get(Class("NSError"), Selector("errorWithDomain:code:userInfo:"), domain.Handle, (nint)(-3001), 0);
                Send(task, Selector("didFailWithError:"), failure);
            }
        }
        finally
        {
            _loads.Remove(task);
            source.Dispose();
            Send(task, Selector("release"));
        }
    }

    private static void SendResponse(nint task, nint url, WebResourceResponse response)
    {
        using var pool = new MacAutoreleasePool();
        nint headers = Get(Class("NSMutableDictionary"), Selector("dictionary"));
        foreach (var field in response.Headers())
        {
            using var name = new MacString(field.Key);
            using var value = new MacString(field.Value);
            Send(headers, Selector("setObject:forKey:"), value.Handle, name.Handle);
        }
        nint result = InitResponse(Get(Class("NSHTTPURLResponse"), Selector("alloc")),
            Selector("initWithURL:statusCode:HTTPVersion:headerFields:"), url, response.Status, 0, headers);
        Send(task, Selector("didReceiveResponse:"), result);
        Send(result, Selector("release"));
    }

    private static unsafe void SendBytes(nint task, byte[] bytes, int count)
    {
        using var pool = new MacAutoreleasePool();
        fixed (byte* pointer = bytes)
        {
            var data = Get(Class("NSData"), Selector("dataWithBytes:length:"), pointer, (nuint)count);
            Send(task, Selector("didReceiveData:"), data);
        }
    }

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial nint InitResponse(nint receiver, nint selector, nint url, nint status, nint version, nint headers);
}
