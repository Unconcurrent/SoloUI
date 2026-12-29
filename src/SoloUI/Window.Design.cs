using System.Runtime.CompilerServices;
using SoloUI.Input;

namespace SoloUI;

public partial class Window
{
    private bool? _usesStandardDesignLayout;
    internal DesignSurface? ActiveDesignSurface { get; private set; }

    // A window with application layout can move other controls in response to a Location write.
    internal bool UsesStandardDesignLayout => _usesStandardDesignLayout ??=
        ((Action<System.Drawing.SizeF>)ArrangeCore).Method.DeclaringType == typeof(Window) &&
        ((Func<System.Drawing.SizeF, System.Drawing.SizeF>)MeasureCore).Method.DeclaringType == typeof(Window) &&
        ((Func<ThemeMetrics, Thickness>)DefaultMargin).Method.DeclaringType == typeof(Control) &&
        ((Func<ThemeMetrics, Thickness>)DefaultPadding).Method.DeclaringType == typeof(Control);

    /// <summary>Attaches one designer session to this shown window.</summary>
    /// <param name="input">The session's single routed input handler.</param>
    /// <param name="overlay">An optional borrowed visual to draw over the window's own controls.</param>
    /// <returns>The attachment to dispose to resume ordinary application input.</returns>
    /// <remarks>Attaching cancels application gestures in progress and refuses application drops until the session ends.</remarks>
    public DesignSurface AttachDesigner(UIHandler<RoutedInputEventArgs> input, VisualPart? overlay) =>
        AttachDesigner(input, overlay, null);

    /// <summary>Attaches a designer and observes the retirement of that exact attachment.</summary>
    /// <param name="input">The session's single routed input handler.</param>
    /// <param name="overlay">An optional borrowed visual drawn over the original window.</param>
    /// <param name="retired">Called synchronously after the attachment stops accepting input.</param>
    /// <returns>The attachment to dispose to resume ordinary application input.</returns>
    public DesignSurface AttachDesigner(UIHandler<RoutedInputEventArgs> input, VisualPart? overlay, Action? retired)
    {
        ArgumentNullException.ThrowIfNull(input);
        VerifyMutable();
        if (!input.HasSingleTarget)
        {
            throw new ArgumentException("A designer attachment takes one input handler.", nameof(input));
        }

        if (Host is not { Native: not null, IsRetiring: false } showing || ActiveDesignSurface is not null)
        {
            throw new InvalidOperationException("Attach a designer to a shown window with no active designer.");
        }

        var session = new DesignSurface(this, input, retired);
        ActiveDesignSurface = session;
        var failures = RetireRoutesForInputMode(session);
        failures.Add(RefreshKeyboardSurfacesCapturing());
        if (!failures.HasFailures && Host == showing && ActiveDesignSurface == session && !showing.IsRetiring && overlay is not null)
        {
            failures.Capture((Window: this, overlay, session), static state =>
                state.Window.Composition.Add(state.overlay, CompositionLayer.Overlay, state.session.RecordOverlay));
        }

        if (failures.HasFailures || ActiveDesignSurface != session || Host != showing || showing.IsRetiring)
        {
            failures.Capture(session, static current => current.Dispose());
            failures.ThrowIfAny();
            throw new InvalidOperationException("This showing ended while the designer was attaching.");
        }

        return session;
    }

    internal void EndDesignSurface(DesignSurface surface, VisualPart? overlay)
    {
        if (ActiveDesignSurface != surface)
        {
            return;
        }

        ActiveDesignSurface = null;
        var failures = RetireRoutesForInputMode(null);
        if (overlay is { Owner: { } owner } && owner == this && !IsDisposingOrDisposed)
        {
            failures.Capture((this, overlay), static state => state.Item1.Composition.Remove(state.overlay));
        }

        failures.Add(RefreshKeyboardSurfacesCapturing());
        failures.ThrowIfAny();
    }

    private CleanupFailures RetireRoutesForInputMode(DesignSurface? current)
    {
        var enteringDesign = current is not null;
        var failures = OwnSurface.Router.RetireInputMode(enteringDesign);
        for (var index = Popups.Count - 1; ActiveDesignSurface == current && index >= 0; index--)
        {
            if (index < Popups.Count && Popups[index].OwnSurface is { Host: not null } surface)
            {
                failures.Add(surface.Router.RetireInputMode(enteringDesign));
            }
        }

        return failures;
    }

    internal void RetireDesignSurface() => ActiveDesignSurface?.Dispose();

    private DesignInitialization? _designInitialization;
    private List<IDisposable>? _designResources;

    /// <summary>Gets the declarations recorded by this window's generated partial.</summary>
    public DesignDefinition? DesignDefinition { get; private set; }

    /// <summary>Records this window's generated construction using ordinary factories, values and events.</summary>
    /// <param name="sourcePath">The generated partial's file path, supplied by the compiler.</param>
    /// <returns>The recording scope to end after construction and binding.</returns>
    protected DesignInitialization BeginDesignInitialization([CallerFilePath] string sourcePath = "")
    {
        VerifyMutable();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        if (_designInitialization is not null || DesignDefinition is not null)
        {
            throw new InvalidOperationException("This window already has a design initialization.");
        }

        return _designInitialization = new DesignInitialization(this, sourcePath);
    }

    internal void EndDesignInitialization(DesignInitialization initialization, DesignDefinition? definition)
    {
        if (_designInitialization == initialization)
        {
            _designInitialization = null;
            DesignDefinition = definition;
        }
    }

    internal void OwnDesignResource(IDisposable resource)
    {
        if (resource is Control or ControlPart)
        {
            throw new ArgumentException("Adopt controls and parts through their actual content relationship.", nameof(resource));
        }
        var resources = _designResources ??= [];
        if (resources.Contains(resource, ReferenceEqualityComparer.Instance))
        {
            throw new ArgumentException("The window already owns this authored asset.", nameof(resource));
        }
        resources.Add(resource);
    }

    private CleanupFailures ReleaseDesignInitialization()
    {
        var failures = default(CleanupFailures);
        if (ActiveDesignSurface is { } active) { failures.Capture(active, static current => current.Dispose()); }
        if (_designInitialization is { } pending) { failures.Capture(pending, static current => current.Abandon()); }
        DesignDefinition = null;
        var resources = _designResources;
        _designResources = null;
        if (resources is not null)
        {
            for (int index = resources.Count - 1; index >= 0; index--)
            {
                failures.Capture(resources[index], static resource => resource.Dispose());
            }
        }
        return failures;
    }

    /// <summary>The immutable design declarations of a window.</summary>
    public static new DesignTable<Window> DesignInfo { get; } = DesignTable.Extend<Window>(Control.DesignInfo, static () => new Window())
        .CodeOnly(nameof(PersonalizationKey), "Application code identifies independent window scopes.")
        .CodeOnly(nameof(Zoom), "The person who uses the application chooses it at runtime.")
        .CodeOnly(nameof(ShowWithoutActivation), "The first Windows showing stays in the background.")
        .Value(nameof(Title), static window => window.Title, static (window, value) => window.Title = value,
            static (Window window, out string value) => window.ReadDeclaredTitle(out value),
            static window => window.ResetTitle(), CodeWriters.StringLiteral)
        .Value(nameof(HostOwnedWindows), static window => window.HostOwnedWindows,
            static (window, value) => window.HostOwnedWindows = value,
            static (Window window, out bool value) => (value = window.HostOwnedWindows) || window._hostOwnedWindows.HasValue,
            static window => window.Set(ref window._hostOwnedWindows, null, Affects.None), CodeWriters.Boolean)
        .Value(nameof(State), static window => window.State, static (window, value) => window.State = value,
            static (Window window, out WindowState value) => window.TryGetRequestedState(out value),
            static window => window.ResetState(), WriteWindowState)
        .Value(nameof(Theme), static window => window.Theme, static (window, value) => window.Theme = value,
            static (Window window, out Theme? value) => (value = window._theme) is not null,
            static window => window.ResetTheme(), WriteTheme)
        .Reference(nameof(Icon), static window => window.Icon, static (window, value) => window.Icon = value)
        .CodeOnly(nameof(DialogResult), "The active modal operation supplies its result at runtime.")
        .CodeOnly(nameof(CaptionBackgroundGradient), "An application can initialize a gradient for its caption band.")
        .CodeOnly(nameof(CaptionContent), "The caption slot is initialized before the window is shown.")
        .CodeOnly(nameof(Backdrop), "Native desktop capabilities determine the applied backdrop.")
        .CodeOnly(nameof(PreferClientDecorations), "Native window creation reads this initializer before the window is shown.")
        .Collection<Control>(nameof(Controls), static window => window.Controls,
            static (owner, index, item) => owner.Controls.Insert(index, item),
            static (owner, index) => owner.Controls.RemoveAt(index))
        .Collection<Popup>(nameof(Popups), static window => window.Popups,
            static (owner, index, item) => owner.Popups.Insert(index, item),
            static (owner, index) => owner.Popups.RemoveAt(index))
        .Event<EventArgs>(nameof(TextSelectionChanged), static (window, handler) => window.TextSelectionChanged += handler,
            static (window, handler) => window.TextSelectionChanged -= handler, isDefault: false)
        .Event<EventArgs>(nameof(StateChanged), static (window, handler) => window.StateChanged += handler,
            static (window, handler) => window.StateChanged -= handler, isDefault: false)
        .Event<EventArgs>(nameof(ActivationChanged), static (window, handler) => window.ActivationChanged += handler,
            static (window, handler) => window.ActivationChanged -= handler, isDefault: false)
        .Event<ClosingEventArgs>(nameof(Closing), static (window, handler) => window.Closing += handler,
            static (window, handler) => window.Closing -= handler, isDefault: false)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    private bool ReadDeclaredTitle(out string value)
    {
        value = Title;
        return _title is not null;
    }

    private static string WriteWindowState(DesignWriteContext context, WindowState value) => $"global::SoloUI.WindowState.{value}";

    private static string WriteTheme(DesignWriteContext context, Theme? value) =>
        value is null ? "null" : CodeWriters.Theme(context, value);
}
