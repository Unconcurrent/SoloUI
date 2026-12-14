using System.Drawing;
using SoloUI.Platform;
using SoloUI.Input;

namespace SoloUI;

public abstract partial class Control
{
    /// <summary>Reads the control's shared semantic description on its owning thread.</summary>
    /// <remarks>
    /// Before an attached observer has seen paint, the default relies on ToolTipText or an override.
    /// Ordinary painting does not collect text or icon names. Authored Name and CLR type remain separate.
    /// </remarks>
    /// <returns>The current semantic snapshot.</returns>
    /// <exception cref="ObjectDisposedException">The control has retired.</exception>
    /// <exception cref="InvalidOperationException">The caller is on another thread.</exception>
    public ControlDescription Describe() => Describe(streamText: false);

    internal ControlDescription Describe(bool streamText)
    {
        VerifyPartOwnerAccess();
        ThrowIfTerminal();
        var paint = Surface?.Host?.Application.DescribedPaint(this);
        string paintedText = paint?.Text ?? "";
        bool text = paintedText.Length > 0;
        string name = !string.IsNullOrEmpty(ToolTipText) ? ToolTipText
            : text ? paintedText : paint?.IconNames ?? "";
        var origin = WindowOrigin;
        var bounds = new RectangleF(origin.X, origin.Y, Bounds.Width, Bounds.Height);
        var description = new ControlDescription
        {
            StreamText = streamText,
            Name = name,
            Role = !Children.IsEmpty || text && paint is { HasIcons: true } ? ControlRole.Group
                : text ? ControlRole.Text : paint is { HasIcons: true } ? ControlRole.Image
                : paint is null && name.Length > 0 ? ControlRole.Group : ControlRole.Decorative,
            Bounds = bounds,
            State = ReadDescriptionState(bounds),
            Actions = Focusable ? ControlAction.Focus : ControlAction.None,
        };
        DescribeCore(ref description);
        return description;
    }

    private ControlDescriptionState ReadDescriptionState(RectangleF bounds)
    {
        var state = ControlDescriptionState.None;
        bool visible = true, enabled = true;
        var clip = PhysicalBounds;
        for (var current = this; current is not null; current = current._parent)
        {
            visible &= current.Visible && !current._presentationHidden;
            enabled &= current.Enabled;
            if (current != this && !clip.IsEmpty) { clip = Rectangle.Intersect(clip, current.PhysicalBounds); }
        }
        if (visible) { state |= ControlDescriptionState.Visible; }
        if (enabled) { state |= ControlDescriptionState.Enabled; }
        if (HasKeyboardFocus) { state |= ControlDescriptionState.Focused; }
        if (Focusable) { state |= ControlDescriptionState.Focusable; }
        if (IsBusy) { state |= ControlDescriptionState.Busy; }
        if (!visible || Surface?.Host is not { } host || bounds.Width <= 0 || bounds.Height <= 0 || clip.IsEmpty ||
            !bounds.IntersectsWith(new RectangleF(PointF.Empty, host.Configuration.Size)))
        { state |= ControlDescriptionState.Offscreen; }
        return state;
    }

    /// <summary>Fills semantic information, starting with the control's ordinary name, state and bounds.</summary>
    /// <param name="description">The shared description to refine.</param>
    protected virtual void DescribeCore(ref ControlDescription description) { }

    /// <summary>Performs one described operation through the control's existing semantic implementation.</summary>
    /// <param name="action">One nonzero operation.</param>
    /// <param name="value">The optional value for the operation.</param>
    /// <returns>False when the operation or current routing/state refuses it.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The action is zero, combined or unknown.</exception>
    /// <exception cref="ObjectDisposedException">The control has retired.</exception>
    public ValueTask<bool> PerformDescriptionActionAsync(ControlAction action, string? value = null)
    {
        VerifyPartOwnerAccess();
        ThrowIfTerminal();
        return CanPerformDescriptionAction(action, Describe().Actions) ? PerformDescriptionActionCoreAsync(action, value) : new(false);
    }

    internal bool CanPerformDescriptionAction(ControlAction action, ControlAction supported)
    {
        uint bits = (uint)action;
        if (bits == 0 || (bits & (bits - 1)) != 0 || bits > (uint)ControlAction.Decrement)
        { throw new ArgumentOutOfRangeException(nameof(action)); }
        return CanTakeInput && Surface?.Host is { IsRouteSuspended: false } && Window?.IsModalBlocked != true &&
            (supported & action) != 0;
    }

    internal (int Membership, int Order) DescriptionChildrenRevision => (_childrenVersion, PublicChildrenRevision);

    internal bool HasDescriptionPopupOrigin => Surface is { } surface && surface.Router.ImplicitOrigin != InputOrigin.None;

    /// <summary>Gets the current captured input cause, including an admitted native accessibility invocation.</summary>
    protected InvocationContext DescriptionActionInvocation => Surface?.Router.DescriptionInvocation(this) ?? default;

    /// <summary>Handles a supported semantic operation; the base handles focus only.</summary>
    /// <param name="action">The admitted semantic operation.</param>
    /// <param name="value">The operation's optional value.</param>
    /// <returns>Whether the operation was admitted.</returns>
    protected virtual ValueTask<bool> PerformDescriptionActionCoreAsync(ControlAction action, string? value) =>
        new(action == ControlAction.Focus && Focus());

    /// <summary>Invokes the already attached Press behavior without inventing another activation path.</summary>
    /// <returns>Whether the existing activation was admitted.</returns>
    protected ValueTask<bool> InvokeDescriptionActivationAsync() => _activation?.InvokeAsync(DescriptionActionInvocation) ?? new(false);

}
