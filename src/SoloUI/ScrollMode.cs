namespace SoloUI;

/// <summary>Whether a scroll view scrolls along an axis and shows its scroll bar.</summary>
public enum ScrollMode
{
    /// <summary>No scrolling: the content is measured to fit the view along this axis.</summary>
    Disabled,

    /// <summary>Scrolling, with the scroll bar shown only when the content is larger than the view.</summary>
    Auto,

    /// <summary>Scrolling, with the scroll bar always shown.</summary>
    Always,
}
