using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsWebView
{
    private CancellationTokenSource? _documentRequests;

    private void CancelDocumentRequests() => WebResourceTable.RetireDocument(ref _documentRequests);

    private unsafe int FilterResources()
    {
        fixed (char* pattern = WebResourceTable.Origin + "/*")
        {
            return WebView2Abi.Call(_web, 57, (nint)pattern, 0);
        }
    }

    private int OnResource(nint args)
    {
        int status = WebView2Abi.ReadPointer(args, 3, out var request);
        if (status < 0) { return status; }
        try
        {
            string url = WebView2Abi.ReadString(request, 3) ?? string.Empty;
            string method = WebView2Abi.ReadString(request, 5) ?? string.Empty;
            string? range = RangeOf(request);
            status = WebView2Abi.ReadPointer(args, 6, out var deferral);
            if (status < 0) { return status; }
            WebView2Abi.AddRef(args);
            _site.Application.Boundary.Observe(RespondAsync(args, deferral, url, method, range));
            return 0;
        }
        finally { WindowsCom.Release(request); }
    }

    private static unsafe string? RangeOf(nint request)
    {
        if (WebView2Abi.ReadPointer(request, 9, out var headers) < 0) { return null; }
        nint text = 0;
        try
        {
            fixed (char* name = "Range")
            {
                return WebView2Abi.Call(headers, 3, (nint)name, (nint)(&text)) >= 0 ? Marshal.PtrToStringUni(text) : null;
            }
        }
        finally
        {
            WindowsCom.CoTaskMemFree(text);
            WindowsCom.Release(headers);
        }
    }

    private async ValueTask RespondAsync(nint args, nint deferral, string url, string method, string? range)
    {
        try
        {
            var lifetime = _documentRequests ??= new();
            var response = WebView2Abi.ReadString(_web, 4) == "about:blank" && _site.Resources is { } table
                ? await table.OpenAsync(url, method, range, lifetime.Token) : new WebResourceResponse(404);
            if (_closed || lifetime.IsCancellationRequested) { response.Dispose(); return; }
            CompleteResource(args, response);
        }
        finally
        {
            _ = WebView2Abi.Call(deferral, 3);
            WindowsCom.Release(deferral);
            WindowsCom.Release(args);
        }
    }

    private unsafe void CompleteResource(nint args, WebResourceResponse response)
    {
        var headers = string.Join("\r\n", response.Headers().Select(pair => pair.Key + ": " + pair.Value));
        var stream = response.HasBody ? WebResourceStream.Create(response) : 0;
        nint native = 0;
        try
        {
            var create = (delegate* unmanaged[Stdcall]<nint, nint, int, char*, char*, nint*, int>)WindowsCom.Method(_environment, 4);
            int status;
            fixed (char* reason = response.Status == 206 ? "Partial Content" : response.Status == 200 ? "OK" : "Error")
            fixed (char* fields = headers)
            {
                status = create(_environment, stream, response.Status, reason, fields, &native);
            }
            if (status >= 0) { status = WebView2Abi.Call(args, 5, native); }
            if (status < 0) { throw WindowsCom.Error("Supply WebView resource", status); }
        }
        finally
        {
            WindowsCom.Release(native);
            if (stream == 0) { response.Dispose(); }
            else { WindowsCom.Release(stream); }
        }
    }
}
