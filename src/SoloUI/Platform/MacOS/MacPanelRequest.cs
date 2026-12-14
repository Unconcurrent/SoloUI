using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal abstract class MacPanelRequest(MacPlatform platform, MacWindow owner, FileDialogOptions options, bool open)
{
    private int _blockReferences = 1;
    private bool _settled;
    private nint _response;
    internal MacWindow Owner { get; } = owner;
    internal nint NativePanel { get; private set; }
    internal bool HasResponse { get; private set; }
    internal bool CancellationRequested => options.CancellationToken.IsCancellationRequested;

    internal bool Begin()
    {
        if (CancellationRequested) { Cancel(); return false; }
        if (!platform.IsLive(Owner) || !MacPanelBlock.IsAvailable)
        {
            Finish(new PlatformException("The AppKit file panel or its owner is unavailable."));
            return false;
        }

        var failure = ParseExtensions(options.Filters, out var extensions);
        if (failure is not null)
        {
            Finish(failure);
            return false;
        }

        NativePanel = Get(Class(open ? "NSOpenPanel" : "NSSavePanel"), Selector(open ? "openPanel" : "savePanel"));
        if (NativePanel == 0)
        {
            Finish(new PlatformException("AppKit refused to create the file panel."));
            return false;
        }
        Get(NativePanel, Selector("retain"));
        SetText("setTitle:", options.Title);
        if (options.InitialDirectory is { } directory)
        {
            using var value = new MacString(directory);
            nint url = Get(Class("NSURL"), Selector("fileURLWithPath:"), value.Handle);
            Send(NativePanel, Selector("setDirectoryURL:"), url);
        }
        if (open)
        {
            Send(NativePanel, Selector("setAllowsMultipleSelection:"), (byte)(options.AllowMultiple ? 1 : 0));
            Send(NativePanel, Selector("setCanChooseDirectories:"), (byte)0);
            Send(NativePanel, Selector("setCanChooseFiles:"), (byte)1);
        }
        else { SetText("setNameFieldStringValue:", options.SuggestedName); }
        SetExtensions(extensions);
        MacPanelBlock.Begin(this);
        return true;
    }

    private void SetText(string selector, string? text)
    {
        if (text is null) { return; }
        using var value = new MacString(text);
        Send(NativePanel, Selector(selector), value.Handle);
    }

    private void SetExtensions(IReadOnlyList<string> extensions)
    {
        if (extensions.Count == 0) { return; }
        var types = Get(Class("NSMutableArray"), Selector("arrayWithCapacity:"), (nuint)extensions.Count);
        foreach (string extension in extensions)
        {
            using var value = new MacString(extension);
            Send(types, Selector("addObject:"), value.Handle);
        }
        Send(NativePanel, Selector("setAllowedFileTypes:"), types);
    }

    internal static PlatformException? ParseExtensions(IReadOnlyList<FileDialogFilter> filters, out IReadOnlyList<string> extensions)
    {
        extensions = [];
        foreach (var filter in filters)
        {
            foreach (var pattern in filter.Patterns)
            {
                if (pattern is "*" or "*.*") { return null; }
            }
        }

        var result = new List<string>();
        foreach (var filter in filters)
        {
            foreach (var pattern in filter.Patterns)
            {
                if (!pattern.StartsWith("*.", StringComparison.Ordinal) || pattern.Length <= 2
                    || pattern.AsSpan(2).ContainsAny('*', '?', '.'))
                {
                    return new PlatformException("The AppKit file panel requires an extension pattern such as *.txt.");
                }
                result.Add(pattern[2..]);
            }
        }
        extensions = result;
        return null;
    }

    internal void RetainBlock() => Interlocked.Increment(ref _blockReferences);

    internal void ReleaseBlock(nint state)
    {
        if (Interlocked.Decrement(ref _blockReferences) == 0) { GCHandle.FromIntPtr(state).Free(); }
    }

    internal void Receive(nint response)
    {
        if (_settled) { return; }
        _response = response;
        HasResponse = true;
        platform.Wake();
    }

    internal void FinishResponse() =>
        Finish(_response == 1 ? null : new OperationCanceledException("The AppKit file panel was cancelled."));

    internal void Cancel()
    {
        if (_settled) { return; }
        _settled = true;
        try
        {
            if (NativePanel != 0)
            {
                Send(Owner.NativeWindow, Selector("endSheet:returnCode:"), NativePanel, (nint)0);
                Send(NativePanel, Selector("orderOut:"), (nint)0);
            }
            Complete(new OperationCanceledException("The owner of the AppKit file panel retired."));
        }
        finally { ReleasePanel(); }
    }

    private void Finish(Exception? failure)
    {
        if (_settled) { return; }
        _settled = true;
        try { Complete(failure); }
        finally { ReleasePanel(); }
    }

    private void ReleasePanel()
    {
        Send(NativePanel, Selector("release"));
        NativePanel = 0;
    }

    protected abstract void Complete(Exception? failure);

    protected static string? PathForUrl(nint url)
    {
        if (url == 0 || Boolean(url, Selector("isFileURL")) == 0) { return null; }
        nint path = Get(url, Selector("path"));
        if (path == 0) { return null; }
        string value = MacServices.ReadString(path);
        return Path.IsPathFullyQualified(value) ? value : null;
    }
}
