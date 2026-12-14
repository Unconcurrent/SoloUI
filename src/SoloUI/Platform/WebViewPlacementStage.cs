namespace SoloUI.Platform;

// A native child applies a placement only together with the published frame it belongs to. A withheld frame leaves the
// latest placement staged, and a placement of an older attachment never replaces a newer one.
internal sealed class WebViewPlacementStage
{
    private WebViewPlacement _staged;
    private long _attachment = long.MinValue;

    internal bool HasStaged { get; private set; }

    internal void Stage(in WebViewPlacement placement)
    {
        if (placement.Attachment < _attachment) { return; }
        _attachment = placement.Attachment;
        _staged = placement;
        HasStaged = true;
    }

    // Called only inside a successful publish.
    internal bool TryTake(out WebViewPlacement placement)
    {
        placement = _staged;
        if (!HasStaged) { return false; }
        HasStaged = false;
        return true;
    }

    internal void Clear() => HasStaged = false;
}
