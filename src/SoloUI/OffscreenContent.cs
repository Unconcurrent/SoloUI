using System.Drawing;

namespace SoloUI;

/// <summary>Retained content laid out and painted in memory without a native window or keyboard focus.</summary>
/// <remarks>Disposing detaches the content without disposing it. The owning window's retirement also detaches it.</remarks>
public sealed class OffscreenContent : IDisposable
{
    private readonly Application _application;
    private readonly Control _viewport;
    private Theme? _theme;
    internal WindowHost Host { get; }

    internal OffscreenContent(Application application, Window owner, Control content, Control viewport)
    {
        _application = application;
        _viewport = viewport;
        Content = content;
        var root = new SurfaceRoot(content, owner, new Text.SurfaceTextSelection(static () => { }));
        Host = new WindowHost(application, root, window: null) { Offscreen = this };
        root.Host = Host;
        application.AddOffscreenHost(Host);
        var failures = content.AttachAsSurfaceRoot(owner, root);
        if (failures.HasFailures)
        {
            failures.Add(Retire());
            failures.ThrowIfAny();
        }
    }

    /// <summary>Gets the retained content, whose lifetime remains with the caller.</summary>
    public Control Content { get; }

    internal void Configure()
    {
        var theme = Host.Root.EffectiveTheme;
        if (!ReferenceEquals(_theme, theme))
        {
            _theme = theme;
            Content.Invalidate(Affects.Inherited | Affects.Measure | Affects.Paint);
        }
        var size = _viewport.LocalBounds.Size;
        float scale = _viewport.Surface?.Scale ?? 1;
        var pixels = new Size(LayoutRounding.PhysicalEdge(size.Width, scale), LayoutRounding.PhysicalEdge(size.Height, scale));
        Host.ApplyConfiguration(new(size, pixels, scale, WindowState.Normal, false, SizeF.Empty));
    }

    /// <summary>Stops rendering and detaches the content, leaving it available for ordinary composition.</summary>
    /// <exception cref="InvalidOperationException">Called from another thread.</exception>
    public void Dispose()
    {
        Content.VerifyOwnerThread();
        Retire().ThrowIfAny();
    }

    internal CleanupFailures Retire()
    {
        if (Host.IsRetiring) return default;
        var failures = default(CleanupFailures);
        failures.Capture(this, static current => current._application.ClosePopupHost(current.Host).ThrowIfAny());
        failures.Add(Content.DetachAsSurfaceRoot());
        return failures;
    }
}
