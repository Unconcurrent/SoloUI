namespace SoloUI;

/// <summary>What a property change affects, declared by the property setter through <c>Control.Set</c>. Values combine.</summary>
[Flags]
public enum Affects
{
    /// <summary>Nothing visible, such as <c>Name</c>.</summary>
    None = 0,

    /// <summary>The control's painted area must be painted again.</summary>
    Paint = 1,

    /// <summary>The control's size may change, so it and its ancestors are laid out again, up to a fixed-size ancestor.</summary>
    Measure = 2,

    /// <summary>Values inherited by the control's subtree, such as font, colours or enabled state, must be resolved again.</summary>
    Inherited = 4,
}
