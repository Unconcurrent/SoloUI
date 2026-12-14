using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed unsafe partial class MacServices : IPlatformServices
{
    public IDesktopStatusItems StatusItems { get; } = new MacStatusItems(platform);

    public ApplicationCapabilities Capabilities => new(true, MacPanelBlock.IsAvailable, true, true);

    public ValueTask<Result<string, Exception>> GetClipboardTextAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<Result<string, Exception>>(new(new OperationCanceledException(cancellationToken)));
        }

        using var scope = new MacAutoreleasePool();
        using var type = new MacString("public.utf8-plain-text");
        nint board = Get(Class("NSPasteboard"), Selector("generalPasteboard"));
        nint text = Get(board, Selector("stringForType:"), type.Handle);
        return ValueTask.FromResult<Result<string, Exception>>(text == 0
            ? new(new ClipboardUnavailableException("The AppKit pasteboard has no string."))
            : new(ReadString(text)));
    }

    internal static string ReadString(nint text)
    {
        int length = checked((int)Get(text, Selector("length")));
        return string.Create(length, text, static (destination, value) => CopyText(value, destination));
    }

    internal static void CopyText(nint text, Span<char> destination)
    {
        fixed (char* characters = destination)
        {
            Send(text, Selector("getCharacters:range:"), characters, new MacRange(0, (nuint)destination.Length));
        }
    }

    public Result<ClipboardUnavailableException> SetClipboardText(string text)
    {
        using var scope = new MacAutoreleasePool();
        using var type = new MacString("public.utf8-plain-text");
        using var value = new MacString(text);
        nint board = Get(Class("NSPasteboard"), Selector("generalPasteboard"));
        _ = Get(board, Selector("clearContents"));
        return Boolean(board, Selector("setString:forType:"), value.Handle, type.Handle) != 0
            ? default : new(new ClipboardUnavailableException("AppKit refused the pasteboard string."));
    }

    public ValueTask<Result<Exception>> OpenUrlAsync(Uri url, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<Result<Exception>>(new(new OperationCanceledException(cancellationToken)));
        }

        using var scope = new MacAutoreleasePool();
        using var value = new MacString(url.AbsoluteUri);
        nint nativeUrl = Get(Class("NSURL"), Selector("URLWithString:"), value.Handle);
        nint workspace = Get(Class("NSWorkspace"), Selector("sharedWorkspace"));
        return ValueTask.FromResult<Result<Exception>>(nativeUrl != 0 && Boolean(workspace, Selector("openURL:"), nativeUrl) != 0
            ? default : new(new PlatformException("NSWorkspace refused the URL.")));
    }

    public FontFallbackCandidates GetFallbackFaces(FontQuery query) => MacFonts.Fallback(query);

    public IReadOnlyList<SystemFontFace> GetFamilyFaces(string family) => MacFonts.Family(family);

    public IReadOnlyList<string> GetFontFamilyNames() => MacFonts.FamilyNames();
}
