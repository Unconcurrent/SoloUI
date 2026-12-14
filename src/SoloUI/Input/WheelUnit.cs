namespace SoloUI.Input;

/// <summary>The unit of a routed wheel delta.</summary>
public enum WheelUnit
{
    /// <summary>Lines, with the applicable system wheel preference already applied.</summary>
    Lines,

    /// <summary>Logical pixels.</summary>
    Pixels,

    /// <summary>Pages, including fractions, resolved by each receiving scroller.</summary>
    Pages,
}
