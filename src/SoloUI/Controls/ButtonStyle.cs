namespace SoloUI.Controls;

/// <summary>Selects the matching background and foreground theme roles of a button.</summary>
public enum ButtonStyle
{
    /// <summary>Uses Primary and PrimaryForeground for the main action.</summary>
    Primary,

    /// <summary>Uses Secondary and SecondaryForeground for an ordinary action.</summary>
    Secondary,

    /// <summary>Uses Destructive and DestructiveForeground for a destructive action.</summary>
    Destructive,

    /// <summary>Uses Foreground with a transparent face and themed interaction states.</summary>
    Ghost,
}
