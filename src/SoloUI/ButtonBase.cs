using SoloUI.Input;

namespace SoloUI;

/// <summary>
/// The base of Button, LinkLabel, ToggleButton, CheckBox, RadioButton, Toggle and menu items: a control with an
/// <see cref="Press"/> already attached.
/// </summary>
/// <remarks>A designer edits the caption and icon as values.</remarks>
public abstract partial class ButtonBase : Control
{
    /// <summary>Creates the control with its activation attached; it can take focus.</summary>
    protected ButtonBase() => Press = new Press(this, (_, args) => OnClick(args));

    /// <summary>Gets the action's shared event authoring description.</summary>
    public static new DesignTable<ButtonBase> DesignInfo { get; } =
        DesignTable.Extend<ButtonBase>(Control.DesignInfo, factory: null)
            .Event<ActivationEventArgs>(nameof(Click), static (button, handler) => button.Click += handler,
                static (button, handler) => button.Click -= handler, isDefault: true)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Occurs when the user activates the control, after <see cref="OnClick"/>.</summary>
    public event UIHandler<ActivationEventArgs>? Click
    {
        add => Press.Click += value;
        remove => Press.Click -= value;
    }

    /// <summary>Gets the control's activation: press state, Busy and the busy-blocking opt-out.</summary>
    public Press Press { get; }

    /// <summary>Handles an activation before the <see cref="Click"/> event, for example to flip a toggle's state.</summary>
    /// <param name="e">The captured activation arguments.</param>
    /// <returns>A task completing when handling finished; the control is Busy until then.</returns>
    protected virtual ValueTask OnClick(ActivationEventArgs e) => default;
}
