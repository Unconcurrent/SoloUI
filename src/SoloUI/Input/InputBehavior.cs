namespace SoloUI.Input;

/// <summary>The fixed stage where an input behavior receives unhandled input.</summary>
public enum InputBehaviorPhase
{
    /// <summary>Registers or claims a gesture before activation.</summary>
    Gesture,
    /// <summary>Offers activation before text and movement defaults.</summary>
    Activation,
    /// <summary>Offers text editing or command defaults.</summary>
    Text,
    /// <summary>Offers scrolling and other viewport defaults.</summary>
    Scroll,
}

/// <summary>A composed control behavior using the normal routed input lifetime.</summary>
public abstract class InputBehavior : ControlPart
{
    /// <summary>Creates a behavior for one fixed phase.</summary>
    /// <param name="phase">The phase where it receives unhandled input.</param>
    protected InputBehavior(InputBehaviorPhase phase)
    {
        if (phase is < InputBehaviorPhase.Gesture or > InputBehaviorPhase.Scroll)
        {
            throw new ArgumentOutOfRangeException(nameof(phase));
        }

        Phase = phase;
    }

    /// <summary>Gets the fixed stage of this behavior in routed delivery.</summary>
    public InputBehaviorPhase Phase { get; }

    /// <summary>Handles an unhandled pointer delivery during this behavior's phase.</summary>
    protected virtual ValueTask OnPointerAsync(PointerRouteKind kind, PointerEventArgs args) => default;

    /// <summary>Handles an unhandled key delivery during this behavior's phase.</summary>
    protected virtual ValueTask OnKeyAsync(bool isDown, KeyEventArgs args) => default;

    /// <summary>Handles unconsumed wheel motion during this behavior's phase.</summary>
    protected virtual ValueTask OnWheelAsync(WheelEventArgs args) => default;

    internal ValueTask Pointer(PointerRouteKind kind, PointerEventArgs args) => OnPointerAsync(kind, args);

    internal ValueTask Key(bool isDown, KeyEventArgs args) => OnKeyAsync(isDown, args);

    internal ValueTask Wheel(WheelEventArgs args) => OnWheelAsync(args);
}
