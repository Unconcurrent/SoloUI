using SoloUI.Controls;

namespace SoloUI.Input;

/// <summary>Describes an activation and its captured presenter.</summary>
public sealed class ActivationEventArgs : EventArgs
{
    internal ActivationEventArgs()
    {
    }

    /// <summary>Gets the captured invocation. Copy it to retain it beyond event delivery.</summary>
    public InvocationContext Invocation { get; internal set; }

    /// <summary>Gets the captured item when this command came from an item context menu. Copy it to retain it.</summary>
    public ItemContextMenuTarget? ItemTarget { get; internal set; }
}
