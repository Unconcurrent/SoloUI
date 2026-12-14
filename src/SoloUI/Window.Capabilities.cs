using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

/// <summary>Optional desktop operations supported for a shown window.</summary>
/// <param name="InteractiveMove">Support for a pointer-driven native move.</param>
/// <param name="InteractiveResize">Support for a pointer-driven native resize.</param>
/// <param name="SystemMenu">Support for the native window menu.</param>
/// <param name="ProgrammaticPositioning">Support for placing one window relative to another.</param>
public readonly record struct WindowCapabilities(
    bool InteractiveMove, bool InteractiveResize, bool SystemMenu, bool ProgrammaticPositioning)
{
    /// <summary>Gets whether the provider can ask the system to activate this window.</summary>
    public bool Activation { get; init; }
}

/// <summary>The side of a reference window requested for relative placement.</summary>
public enum PlacementSide
{
    /// <summary>Place to the left of the reference window.</summary>
    Left,
    /// <summary>Place above the reference window.</summary>
    Above,
    /// <summary>Place to the right of the reference window.</summary>
    Right,
    /// <summary>Place below the reference window.</summary>
    Below,
}

internal enum WindowPairAnchor { Owner, First, Second }

internal readonly record struct WindowPairPlacement(
    PlacementSide First, PlacementSide Second, WindowPairAnchor Anchor = WindowPairAnchor.Owner);

public partial class Window
{
    /// <summary>Gets the backend support for this showing, independent of request permission or success.</summary>
    public WindowCapabilities Capabilities => RequireNativeShowing().Capabilities;

    private readonly ValueChangeEvent<EventArgs> _activationChanged;

    /// <summary>Gets whether the native backend has confirmed this showing is active.</summary>
    public bool IsActive
    {
        get { ObserveFocus(); return Host is { IsRetiring: false, IsActive: true }; }
    }

    /// <summary>Occurs when the native backend confirms activation or deactivation.</summary>
    public event UIHandler<EventArgs> ActivationChanged
    {
        add => _activationChanged.Add(value);
        remove => _activationChanged.Remove(value);
    }

    /// <summary>Asks the system to activate this showing.</summary>
    /// <param name="invocation">The original input invocation, if any.</param>
    /// <returns>Whether the request was issued or refused. Observe <see cref="ActivationChanged"/> for native confirmation.</returns>
    public ValueTask<Result<PlatformException>> RequestActivationAsync(InvocationContext invocation = default)
    {
        var native = RequireNativeShowing();
        if (IsModalBlocked)
        {
            return new(new Result<PlatformException>(new PlatformException("A modal dialog blocks activation of its owner.")));
        }
        IPlatformSurface? source = null;
        InputOrigin origin = default;
        if (invocation.Kind != InvocationKind.Programmatic)
        {
            if (invocation.Presenter?.Surface is not { Host: { IsRetiring: false, Surface: { } live } sourceHost } route
                || sourceHost.Application != Host?.Application || invocation.OriginFor(route) is not { Token: > 0 } routed)
            {
                return new(new Result<PlatformException>(new PlatformException("The original window input is no longer available.")));
            }
            source = live;
            origin = routed;
        }
        return native.RequestActivationAsync(source, origin);
    }

    internal Result<PlatformException> RequestDesktopActivation(string token)
    {
        var native = RequireNativeShowing();
        return IsModalBlocked ? new(new PlatformException("A modal dialog blocks activation of its owner."))
            : native.RequestDesktopActivation(token);
    }

    internal void ReportActivationChanged()
    {
        if (_titleBar is { LinuxCaption: not null } title) { title.Invalidate(Affects.Paint); }
        _activationChanged.Raise(EventArgs.Empty);
    }

    /// <summary>Asks the backend to place this shown window relative to another shown window.</summary>
    /// <param name="reference">The shown reference window.</param>
    /// <param name="side">The requested side of the reference window.</param>
    /// <param name="gap">The logical distance between the two windows.</param>
    /// <returns>Whether the backend issued the request, or its explicit refusal.</returns>
    public Result<PlatformException> PlaceBeside(Window reference, PlacementSide side, float gap)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (reference == this)
        {
            throw new ArgumentException("Choose a different reference window.", nameof(reference));
        }

        if (side is < PlacementSide.Left or > PlacementSide.Below)
        {
            throw new ArgumentOutOfRangeException(nameof(side));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(gap);
        if (!float.IsFinite(gap))
        {
            throw new ArgumentOutOfRangeException(nameof(gap));
        }

        var native = RequireNativeShowing();
        var other = reference.RequireNativeShowing();
        if (Host?.Application != reference.Host?.Application)
        {
            throw new ArgumentException("The reference window belongs to another application.", nameof(reference));
        }

        return native.PlaceBeside(other, side, gap);
    }

    internal bool TryPlacePairBeside(Window first, Window second, ReadOnlySpan<WindowPairPlacement> placements, float gap) =>
        RequireNativeShowing().TryPlacePairBeside(first.RequireNativeShowing(), second.RequireNativeShowing(), placements, gap);

    private IPlatformWindow RequireNativeShowing()
    {
        VerifyMutable();
        return Host is { IsRetiring: false, Surface: { } surface } ? surface
            : throw new InvalidOperationException("This operation requires a shown window.");
    }
}
