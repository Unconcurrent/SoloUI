using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI.Inspection;

public sealed partial class InspectorSession
{
    private readonly Dictionary<WindowHost, PointerButtons> _simulatedButtons = [];
    /// <summary>Injects pointer input through the ordinary routing pipeline; it carries no native user activation.</summary>
    /// <param name="target">The surface recipient, also validated for row recycling.</param>
    /// <param name="phase">Move, Down, Up or Click.</param>
    /// <param name="position">The position in surface logical units.</param>
    /// <param name="button">The changed button.</param>
    /// <returns>The state after injection, or a refusal.</returns>
    public Result<InspectorState, InspectorException> SendPointer(InspectorTarget target, string phase, PointF position,
        PointerButton button = PointerButton.Left) => Run(() =>
    {
        var host = InputHost(target);
        var before = State(target);
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y))
        { throw Failure("InvalidValue", "Pointer coordinates must be finite."); }
        if (phase == "Click")
        {
            Inject(PointerInputKind.Down);
            _pump?.Invoke();
            if (!host.IsRetiring) { Inject(PointerInputKind.Up); }
        }
        else
        {
            var kind = phase switch
            {
                "Move" => PointerInputKind.Move,
                "Down" => PointerInputKind.Down,
                "Up" => PointerInputKind.Up,
                _ => throw Failure("Unavailable", "Unknown pointer phase."),
            };
            Inject(kind);
        }
        _pump?.Invoke();
        return AfterInput(target, before);

        void Inject(PointerInputKind kind)
        {
            if (host.Native is IInspectorInput injection) { injection.InjectInspectorPointer(kind, host.ToSystem(position), button); }
            else
            {
                var edge = button switch
                {
                    PointerButton.Left => PointerButtons.Left,
                    PointerButton.Middle => PointerButtons.Middle,
                    PointerButton.Right => PointerButtons.Right,
                    _ => PointerButtons.None,
                };
                var buttons = _simulatedButtons.GetValueOrDefault(host);
                if (kind == PointerInputKind.Down) { buttons |= edge; }
                else if (kind == PointerInputKind.Up) { buttons &= ~edge; }
                _simulatedButtons[host] = buttons;
                host.Pointer(new(kind, host.ToSystem(position), button, buttons, KeyModifiers.None,
                    _application.Time.GetTimestamp(), default));
            }
        }
    });

    /// <summary>Injects a key transition through the normal keyboard router.</summary>
    /// <param name="target">The recipient whose surface currently owns keyboard focus.</param>
    /// <param name="key">The logical key.</param>
    /// <param name="down">Whether this is a press.</param>
    /// <param name="modifiers">The modifiers already held.</param>
    /// <returns>The current state or a refusal.</returns>
    public Result<InspectorState, InspectorException> Key(InspectorTarget target, Key key, bool down,
        KeyModifiers modifiers = KeyModifiers.None) => Run(() =>
    {
        var host = InputHost(target);
        var before = State(target);
        if (!Enum.IsDefined(key) || key == Input.Key.None) { throw Failure("InvalidValue", "Unknown logical key."); }
        ValidateModifiers(modifiers);
        if (!target.Control.HasKeyboardFocus) { throw Failure("Refused", "The target does not own keyboard focus."); }
        if (host.Native is IInspectorInput injection) { injection.InjectInspectorKey(key, down, modifiers); }
        else { host.Key(new(down, key, key, modifiers, false, _application.Time.GetTimestamp(), default)); }
        _pump?.Invoke();
        return AfterInput(target, before);
    });

    /// <summary>Injects committed text and composition, including explicit surrounding deletion.</summary>
    /// <param name="target">The focused text recipient.</param>
    /// <param name="committed">The committed text.</param>
    /// <param name="composition">The current preedit, or empty to finish composition.</param>
    /// <param name="deleteBefore">UTF-16 units to delete before the selection.</param>
    /// <param name="deleteAfter">UTF-16 units to delete after the selection.</param>
    /// <returns>The current state or a refusal.</returns>
    public Result<InspectorState, InspectorException> Text(InspectorTarget target, string committed, string composition = "",
        int deleteBefore = 0, int deleteAfter = 0) => Run(() =>
    {
        var host = InputHost(target);
        var before = State(target);
        if (!target.Control.HasKeyboardFocus) { throw Failure("Refused", "The target does not own text focus."); }
        if (host.Native is not IInspectorInput injection)
        { throw Failure("Unavailable", "Use browser-driver text input in a live browser."); }
        ArgumentOutOfRangeException.ThrowIfNegative(deleteBefore);
        ArgumentOutOfRangeException.ThrowIfNegative(deleteAfter);
        if (!injection.InjectInspectorText(committed, composition, deleteBefore, deleteAfter))
        { throw Failure("Refused", "The input method is not ready for this target."); }
        _pump?.Invoke();
        return AfterInput(target, before);
    });

    /// <summary>Injects scrolling through the normal wheel router.</summary>
    /// <param name="target">The recipient.</param>
    /// <param name="position">The surface position.</param>
    /// <param name="horizontal">The horizontal logical-pixel delta.</param>
    /// <param name="vertical">The vertical logical-pixel delta.</param>
    /// <returns>The control state after routing.</returns>
    public Result<InspectorState, InspectorException> Scroll(InspectorTarget target, PointF position,
        float horizontal, float vertical) => Run(() =>
    {
        var host = InputHost(target);
        var before = State(target);
        if (!float.IsFinite(horizontal) || !float.IsFinite(vertical) || !float.IsFinite(position.X) || !float.IsFinite(position.Y))
        { throw Failure("InvalidValue", "Scroll coordinates and deltas must be finite."); }
        host.Wheel(new(host.ToSystem(position), horizontal, vertical, WheelUnit.Pixels, KeyModifiers.None,
            _application.Time.GetTimestamp(), default));
        _pump?.Invoke();
        return AfterInput(target, before);
    });

    /// <summary>Injects touch contacts through the shared touch router.</summary>
    /// <param name="target">The recipient.</param>
    /// <param name="phase">Down, Move, Up or Cancel.</param>
    /// <param name="contact">The contact identity.</param>
    /// <param name="position">The surface position.</param>
    /// <returns>The control state after routing.</returns>
    public Result<InspectorState, InspectorException> Touch(InspectorTarget target, string phase, long contact, PointF position) =>
        Run(() =>
        {
            var host = InputHost(target);
            var before = State(target);
            var kind = phase switch
            {
                "Down" => TouchInputKind.Down,
                "Move" => TouchInputKind.Move,
                "Up" => TouchInputKind.Up,
                "Cancel" => TouchInputKind.Cancel,
                _ => throw Failure("Unavailable", "Unknown touch phase."),
            };
            host.Touch(new(kind, new(0, contact), host.ToSystem(position), _application.Time.GetTimestamp(), default));
            _pump?.Invoke();
            return AfterInput(target, before);
        });

    /// <summary>Requests focus directly, a semantic operation distinct from injected input.</summary>
    /// <param name="target">The control.</param>
    /// <returns>The resulting state, or refusal.</returns>
    public Result<InspectorState, InspectorException> Focus(InspectorTarget target) => Run(() =>
    {
        InputHost(target);
        var before = State(target);
        if (!target.Control.Focus()) { throw Failure("Refused", "The target cannot receive focus."); }
        _pump?.Invoke();
        return AfterInput(target, before);
    });

    /// <summary>Selects a realized keyed record directly, separately from routed input.</summary>
    /// <param name="target">The row reference.</param>
    /// <returns>The resulting state.</returns>
    public Result<InspectorState, InspectorException> Select(InspectorTarget target) => Run(() =>
    {
        InputHost(target);
        var before = State(target);
        if (target.Control is not ItemView view || target.Source is not { } source || target.Key is not { } key)
        { throw Failure("Unavailable", "Selection requires a realized keyed row."); }
        view.Select(source.GetOrderSnapshot()?.IndexOfKey(key) ?? source.IndexOfKey(key));
        _pump?.Invoke();
        return AfterInput(target, before);
    });

    private InspectorState AfterInput(InspectorTarget target, InspectorState before)
    {
        try { return State(Validate(target)); }
        catch (InspectorException error) when (error.Code == "StaleTarget") { return before.AsRetired(); }
    }

    private static void ValidateModifiers(KeyModifiers modifiers)
    {
        if ((modifiers & ~(KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0)
        { throw Failure("InvalidValue", "Input modifiers must combine Shift, Control, Alt and Meta."); }
    }

    private WindowHost InputHost(InspectorTarget target)
    {
        var control = Validate(target).Control;
        if (!control.CanTakeInput || control.Surface?.Host is not { IsRouteSuspended: false } host ||
            control.Window?.IsModalBlocked == true)
        { throw Failure("Refused", "The target is hidden, disabled, modal-blocked or has suspended input."); }
        return host;
    }
}
