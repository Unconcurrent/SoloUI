namespace SoloUI;

/// <summary>
/// The look a control shows, chosen from its combined interaction flags in this order: Disabled, Busy, Pressed while
/// hovered, Hovered, Default. The focus ring is drawn separately, on top of any of them.
/// </summary>
public enum VisualState
{
    /// <summary>The normal look.</summary>
    Default,

    /// <summary>The pointer is over the control.</summary>
    Hovered,

    /// <summary>The control is pressed and the pointer is over it.</summary>
    Pressed,

    /// <summary>An activation handler of the control is still running.</summary>
    Busy,

    /// <summary>The control or one of its ancestors is disabled.</summary>
    Disabled,
}
