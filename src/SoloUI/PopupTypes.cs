namespace SoloUI;

/// <summary>The side of the anchor rectangle a popup appears on.</summary>
public enum PopupSide
{
    /// <summary>Below the anchor, as a dropdown list.</summary>
    Below,

    /// <summary>Above the anchor.</summary>
    Above,

    /// <summary>To the right of the anchor, as a submenu.</summary>
    Right,

    /// <summary>To the left of the anchor.</summary>
    Left,
}

/// <summary>How a popup lines up with its anchor along the side it appears on.</summary>
public enum PopupAlignment
{
    /// <summary>The popup's leading edge meets the anchor's leading edge.</summary>
    Start,

    /// <summary>The popup is centred on the anchor.</summary>
    Center,

    /// <summary>The popup's trailing edge meets the anchor's trailing edge.</summary>
    End,
}

/// <summary>How the system may adjust a popup that would not fit on screen. Values combine.</summary>
[Flags]
public enum PopupAdjustments
{
    /// <summary>No adjustment; the popup may be cut off.</summary>
    None = 0,

    /// <summary>Move the popup to the opposite side of the anchor.</summary>
    Flip = 1,

    /// <summary>Slide the popup along the anchor side.</summary>
    Slide = 2,

    /// <summary>Shrink the popup.</summary>
    Resize = 4,
}

/// <summary>Why a popup closed.</summary>
public enum PopupCloseReason
{
    /// <summary>The application closed it, with <see cref="Popup.Close"/> or by removing it from its window.</summary>
    Code,

    /// <summary>A press outside it, or outside the whole chain it belongs to.</summary>
    OutsideClick,

    /// <summary>Escape, which closes only the innermost popup.</summary>
    Escape,

    /// <summary>Its window was deactivated, which closes every popup that grabs input.</summary>
    OwnerDeactivated,

    /// <summary>The system refused to show it, as when a popup that grabs input was opened after an await.</summary>
    Refused,

    /// <summary>Its window, or the popup it was opened from, closed.</summary>
    OwnerClosed,
}

/// <summary>Describes a popup closing.</summary>
public sealed class PopupClosedEventArgs : EventArgs
{
    /// <summary>Creates the arguments for a popup closed for <paramref name="reason"/>.</summary>
    /// <param name="reason">Why it closed.</param>
    public PopupClosedEventArgs(PopupCloseReason reason) => Reason = reason;

    /// <summary>Gets why the popup closed.</summary>
    public PopupCloseReason Reason { get; }
}
