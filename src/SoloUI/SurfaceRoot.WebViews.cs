using System.Drawing;
using SoloUI.Controls;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class SurfaceRoot
{
    private List<WebView>? _webViews;
    internal WebViewFocusDirection WebViewFocusDirection { get; private set; }

    internal void AddWebView(WebView view)
    {
        (_webViews ??= []).Add(view);
        RequestFrame();
    }

    internal void RemoveWebView(WebView view) => _webViews?.Remove(view);

    internal void PrepareWebViews(IPlatformSurface native, Size pixels, float scale)
    {
        if (_webViews is not { } views) { return; }
        for (int i = 0; i < views.Count; i++) { views[i].PreparePlacement(native, pixels, scale); }
    }

    internal bool StageWebViews()
    {
        if (_webViews is not { } views) { return false; }
        bool changed = false;
        for (int i = 0; i < views.Count; i++) { changed |= views[i].StagePlacement(); }
        return changed;
    }

    internal void CommitWebViews()
    {
        if (_webViews is not { } views) { return; }
        for (int i = 0; i < views.Count; i++) { views[i].CommitPlacement(); }
    }

    internal CleanupFailures RetireWebViews()
    {
        var failures = default(CleanupFailures);
        if (_webViews is not { Count: > 0 } views) { return failures; }
        // A closing view's notification can move or dispose its siblings.
        foreach (var view in views.ToArray())
        {
            failures.Capture((view, this), static state => state.view.RetireShowing(state.Item2));
        }
        return failures;
    }
}
