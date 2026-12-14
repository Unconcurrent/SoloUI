using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal static partial class WpeNative
{
    private const string _soup = "libsoup-3.0.so.0";
    private const string _gio = "libgio-2.0.so.0";

    internal struct Pair
    {
        internal int Reader;
        internal int Writer;
    }

    [LibraryImport(_library, EntryPoint = "webkit_web_view_get_context")]
    internal static partial nint Context(nint web);

    [LibraryImport(_library, EntryPoint = "webkit_web_context_get_security_manager")]
    internal static partial nint SecurityManager(nint context);

    [LibraryImport(_library, EntryPoint = "webkit_security_manager_register_uri_scheme_as_cors_enabled",
        StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void AllowCors(nint manager, string scheme);

    [LibraryImport(_library, EntryPoint = "webkit_web_context_register_uri_scheme", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void RegisterScheme(nint context, string scheme, nint callback, nint data, nint destroy);

    [LibraryImport(_library, EntryPoint = "webkit_uri_scheme_request_get_web_view")]
    internal static partial nint RequestView(nint request);

    [LibraryImport(_library, EntryPoint = "webkit_uri_scheme_request_get_uri")]
    internal static partial nint SchemeRequestUri(nint request);

    [LibraryImport(_library, EntryPoint = "webkit_uri_scheme_request_get_http_headers")]
    internal static partial nint RequestHeaders(nint request);

    [LibraryImport(_library, EntryPoint = "webkit_uri_scheme_request_get_http_method")]
    internal static partial nint RequestMethod(nint request);

    [LibraryImport(_library, EntryPoint = "webkit_uri_scheme_response_new")]
    internal static partial nint NewResponse(nint stream, long length);

    [LibraryImport(_library, EntryPoint = "webkit_uri_scheme_response_set_status")]
    internal static partial void SetStatus(nint response, uint status, nint reason);

    [LibraryImport(_library, EntryPoint = "webkit_uri_scheme_response_set_content_type", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void SetContentType(nint response, string type);

    [LibraryImport(_library, EntryPoint = "webkit_uri_scheme_response_set_http_headers")]
    internal static partial void SetHeaders(nint response, nint headers);

    [LibraryImport(_library, EntryPoint = "webkit_uri_scheme_request_finish_with_response")]
    internal static partial void FinishResponse(nint request, nint response);

    [LibraryImport(_soup, EntryPoint = "soup_message_headers_new")]
    internal static partial nint NewHeaders(int kind);

    [LibraryImport(_soup, EntryPoint = "soup_message_headers_get_one", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint Header(nint headers, string key);

    [LibraryImport(_soup, EntryPoint = "soup_message_headers_append", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void AddHeader(nint headers, string key, string value);

    [LibraryImport(_gio, EntryPoint = "g_unix_input_stream_new")]
    internal static partial nint InputStream(int descriptor, int owns);

    [LibraryImport(_gio, EntryPoint = "g_memory_input_stream_new")]
    internal static partial nint EmptyStream();

    [LibraryImport("libgobject-2.0.so.0", EntryPoint = "g_object_weak_ref")]
    internal static partial void OnFinalized(nint instance, nint callback, nint data);

    [LibraryImport("libc", EntryPoint = "socketpair")]
    internal static partial int SocketPair(int domain, int type, int protocol, out Pair descriptors);
}
