using System.Net.Sockets;
using System.Runtime.InteropServices;
using static SoloUI.Platform.Linux.WpeNative;

namespace SoloUI.Platform.Linux;

internal sealed partial class WpeWebView
{
    private const string _resourceOwner = "soloui-resource-owner";

    private CancellationTokenSource? _documentRequests;

    private void CancelDocumentRequests() => WebResourceTable.RetireDocument(ref _documentRequests);

    private unsafe void ConnectResources()
    {
        WpeGObject.SetData(_web, _resourceOwner, GCHandle.ToIntPtr(_callbacks));
        nint context = Context(_web);
        if (WpeGObject.GetData(context, _resourceOwner) != 0) { return; }
        WpeGObject.SetData(context, _resourceOwner, 1);
        AllowCors(SecurityManager(context), WebResourceTable.Scheme);
        RegisterScheme(context, WebResourceTable.Scheme, (nint)(delegate* unmanaged<nint, nint, void>)&OnResource, 0, 0);
    }

    [UnmanagedCallersOnly]
    private static void OnResource(nint request, nint data)
    {
        var web = RequestView(request);
        var handle = web == 0 ? 0 : WpeGObject.GetData(web, _resourceOwner);
        if (handle == 0)
        {
            CompleteEmpty(request, new(404));
            return;
        }
        var owner = Owner(handle);
        try { owner.BeginResource(request); }
        catch (Exception error) when (owner.HaveReported(error)) { CompleteEmpty(request, new(500)); }
    }

    private void BeginResource(nint request)
    {
        var page = WpeGObject.Text(GetUri(_web));
        if (page is not (null or "about:blank") || site.Resources is not { } table)
        {
            CompleteEmpty(request, new(404));
            return;
        }
        string address = WpeGObject.Text(SchemeRequestUri(request)) ?? string.Empty;
        string method = WpeGObject.Text(RequestMethod(request)) ?? string.Empty;
        nint fields = RequestHeaders(request);
        string? range = fields == 0 ? null : WpeGObject.Text(Header(fields, "Range"));
        site.Application.Boundary.Observe(SupplyAsync(WpeGObject.Ref(request), table, address, method, range));
    }

    private async ValueTask SupplyAsync(nint request, WebResourceTable table, string address, string method, string? range)
    {
        var document = _documentRequests ??= new();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(document.Token, _attachmentCancellation.Token);
        var token = source.Token;
        try
        {
            using var response = await table.OpenAsync(address, method, range, token);
            if (token.IsCancellationRequested) { CompleteEmpty(request, new(499)); return; }
            if (!response.HasBody) { CompleteEmpty(request, response); return; }

            // AF_UNIX, SOCK_STREAM | SOCK_CLOEXEC. The reader belongs to GLib. Socket backpressure bounds the writer.
            if (SocketPair(1, 1 | 0x80000, 0, out var pair) != 0) { CompleteEmpty(request, new(500)); return; }
            using var handle = new SafeSocketHandle(pair.Writer, ownsHandle: true);
            using var writer = new Socket(handle);
            nint input = InputStream(pair.Reader, 1);
            WatchReader(input, source);
            Complete(request, input, response);
            await Task.Run(async () =>
            {
                var bytes = new byte[65536];
                while (!token.IsCancellationRequested)
                {
                    int count = await response.ReadAsync(bytes);
                    if (count == 0) { break; }
                    for (int sent = 0; sent < count;)
                    {
                        int written = await writer.SendAsync(bytes.AsMemory(sent, count - sent), SocketFlags.None, token);
                        if (written == 0) { return; }
                        sent += written;
                    }
                }
            }, token);
        }
        catch (Exception error) when (token.IsCancellationRequested || error is SocketException or IOException)
        {
            // A seek closes the previous input. Source read failures were reported by the response.
        }
        finally { WpeGObject.Unref(request); }
    }

    private static unsafe void WatchReader(nint input, CancellationTokenSource source)
    {
        var handle = GCHandle.Alloc(source);
        OnFinalized(input, (nint)(delegate* unmanaged<nint, nint, void>)&ReaderClosed, GCHandle.ToIntPtr(handle));
    }

    [UnmanagedCallersOnly]
    private static void ReaderClosed(nint data, nint instance)
    {
        var handle = GCHandle.FromIntPtr(data);
        var source = handle.Target as CancellationTokenSource;
        handle.Free();
        try { _ = source?.CancelAsync(); }
        catch (ObjectDisposedException) { /* The producer already finished. */ }
    }

    private static void CompleteEmpty(nint request, WebResourceResponse response) => Complete(request, EmptyStream(), response);

    private static void Complete(nint request, nint input, WebResourceResponse response)
    {
        nint native = NewResponse(input, response.HasBody ? response.Length ?? -1 : 0);
        WpeGObject.Unref(input);
        try
        {
            SetStatus(native, (uint)response.Status, 0);
            SetContentType(native, response.Type);
            nint fields = NewHeaders(1); // SOUP_MESSAGE_HEADERS_RESPONSE
            foreach (var header in response.Headers()) { AddHeader(fields, header.Key, header.Value); }
            SetHeaders(native, fields);
            FinishResponse(request, native);
        }
        finally { WpeGObject.Unref(native); }
    }
}
