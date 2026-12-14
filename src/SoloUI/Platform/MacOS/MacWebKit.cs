using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

// The system WebKit is part of every supported macOS. It is loaded on the first web view, never at startup.
internal static unsafe partial class MacWebKit
{
    internal const string FrameworkPath = "/System/Library/Frameworks/WebKit.framework/WebKit";
    private const string _system = "/usr/lib/libSystem.B.dylib";
    private static nint _module;

    internal static Result<WebViewException> Load() => _module != 0 ? default : Open(FrameworkPath);

    internal static Result<WebViewException> Open(string path)
    {
        if (!NativeLibrary.TryLoad(path, out nint module))
        {
            return new(new WebViewException(WebViewFailure.EngineUnavailable, "The system WebKit framework could not be loaded."));
        }
        if (Class("WKWebView") == 0 || Class("WKWebViewConfiguration") == 0 || Class("WKWebsiteDataStore") == 0)
        {
            return new(new WebViewException(WebViewFailure.EngineUnavailable, "The system WebKit has no WKWebView."));
        }
        _module = module;
        return default;
    }

    // WebKit's completion handlers are blocks. A copied block stays valid until its matching release.
    [LibraryImport(_system, EntryPoint = "_Block_copy")]
    internal static partial nint CopyBlock(nint block);

    [LibraryImport(_system, EntryPoint = "_Block_release")]
    internal static partial void ReleaseBlock(nint block);

    // A block literal stores its function after the isa pointer and two 32-bit fields.
    private static nint BlockFunction(nint block) => *(nint*)(block + 16);

    internal static void Invoke(nint block) =>
        ((delegate* unmanaged<nint, void>)BlockFunction(block))(block);

    internal static void Invoke(nint block, nint argument) =>
        ((delegate* unmanaged<nint, nint, void>)BlockFunction(block))(block, argument);

    internal static void InvokeBoolean(nint block, bool argument) =>
        ((delegate* unmanaged<nint, byte, void>)BlockFunction(block))(block, argument ? (byte)1 : (byte)0);
}
