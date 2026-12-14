namespace SoloUI.Input;

/// <summary>The native device that produced a pointer move or scroll.</summary>
public enum PointerDeviceKind
{
    /// <summary>The originating device could not be identified.</summary>
    Unknown = 0,

    /// <summary>A mouse.</summary>
    Mouse,

    /// <summary>A trackpad.</summary>
    Trackpad,
}
