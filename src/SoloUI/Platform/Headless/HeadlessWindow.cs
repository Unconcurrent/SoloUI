using System.Drawing;

namespace SoloUI.Platform.Headless;

/// <summary>A headless top-level window.</summary>
internal sealed class HeadlessWindow : HeadlessSurface, IPlatformWindow
{
    public WindowCapabilities Capabilities => new(
        InteractiveMove: AllowsMove, InteractiveResize: AllowsResize,
        SystemMenu: ClientCaption?.Actions.HasFlag(ClientCaptionActions.Menu) ?? true, ProgrammaticPositioning: false);

    internal bool AllowsMove { get; set; } = true;
    internal bool AllowsResize { get; set; } = true;
    public ClientCaption? ClientCaption { get; set; }

    internal int DesktopToggleRequests { get; private set; }

    public Result<PlatformException> ToggleAllDesktops()
    {
        if (ClientCaption?.OnAllDesktops is null) { return new(new PlatformException("Desktop switching is unavailable.")); }
        DesktopToggleRequests++;
        return default;
    }

    public WindowBackdropSupport BackdropSupport { get; private set; }

    public WindowBackdrop ApplyBackdrop(WindowBackdrop requested) => new(
        BackdropSupport.Transparency ? requested.OpacityPercent : 100,
        BackdropSupport.Blur switch
        {
            WindowBlurSupport.SystemPreset => requested.BlurPercent > 0 ? 100 : 0,
            WindowBlurSupport.Adjustable => requested.BlurPercent,
            _ => 0,
        });

    internal void ConfigureBackdrop(WindowBackdropSupport support)
    {
        BackdropSupport = support;
        Events.BackdropChanged();
    }

    private SizeF _size;

    public HeadlessWindow(HeadlessPlatform platform, WindowOptions options, ISurfaceEvents events)
        : base(platform, events)
    {
        Options = options;
        Title = options.Title;
        SystemTitleBar = !options.PreferClientDecorations;
        MinimumSize = options.MinimumSize;
        MaximumSize = options.MaximumSize;

        // A system opens a window within its limits, as it resizes one later.
        _size = Clamp(options.Size);
    }

    /// <summary>Gets the options the window was created with.</summary>
    public WindowOptions Options { get; }

    /// <summary>Gets the title the framework last set.</summary>
    public string Title { get; private set; }

    /// <summary>Gets the minimum size the framework last set.</summary>
    public SizeF MinimumSize { get; private set; }

    /// <summary>Gets the maximum size the framework last set.</summary>
    public SizeF MaximumSize { get; private set; }

    /// <summary>Gets or sets whether the "system" draws the title bar, reported with every configuration.</summary>
    public bool SystemTitleBar { get; set; }

    /// <summary>Gets the size a maximized window gets.</summary>
    public SizeF MaximizedSize { get; set; } = new(1920, 1080);

    /// <summary>Gets whether a modal dialog of this window is open, as the framework last reported.</summary>
    public bool IsModalBlocked { get; private set; }

    /// <summary>Gets whether the window is marked as a modal dialog of its owner.</summary>
    public bool IsModal { get; private set; }

    /// <summary>Gets how many interactive moves started with a valid origin.</summary>
    public int MoveCount { get; private set; }

    /// <summary>Gets the edges of the last interactive resize started with a valid origin.</summary>
    public Edges LastResizeEdges { get; private set; }

    internal Exception? ShowFailure { get; init; }

    /// <inheritdoc/>
    public void Show()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (ShowFailure is { } failure)
        {
            throw failure;
        }

        IsVisible = true;
        QueueConfiguration(_size, Platform.DefaultScale, WindowState.Normal, SystemTitleBar);
    }

    /// <inheritdoc/>
    public void Hide()
    {
        ThrowIfDisposed();
        IsVisible = false;
    }

    /// <inheritdoc/>
    public void SetTitle(string title)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(title);
        Title = title;
    }

    /// <inheritdoc/>
    public void SetSizeLimits(in SizeF minimum, in SizeF maximum)
    {
        ThrowIfDisposed();
        MinimumSize = minimum;
        MaximumSize = maximum;

        // A shown window that no longer fits its limits is resized by the system, as compositors enforce them.
        var clamped = Clamp(_size);
        if (clamped != _size)
        {
            _size = clamped;
            if (IsVisible && DeviceConfiguration.State == WindowState.Normal)
            {
                QueueConfiguration(_size, DeviceConfiguration.Scale, WindowState.Normal, SystemTitleBar);
            }
        }
    }

    /// <inheritdoc/>
    public void RequestSize(in SizeF size)
    {
        ThrowIfDisposed();
        _size = Clamp(size);
        if (IsVisible && DeviceConfiguration.State == WindowState.Normal)
        {
            QueueConfiguration(_size, DeviceConfiguration.Scale, WindowState.Normal, SystemTitleBar);
        }
    }

    /// <inheritdoc/>
    public void RequestState(WindowState state)
    {
        ThrowIfDisposed();
        if (!IsVisible)
        {
            return;
        }

        var size = state is WindowState.Maximized or WindowState.FullScreen ? MaximizedSize : _size;
        QueueConfiguration(state == WindowState.Minimized ? SizeF.Empty : size, DeviceConfiguration.Scale, state, SystemTitleBar);
    }

    /// <summary>Injects a configuration chosen by the "system", such as a user resize or a scale change.</summary>
    public void Configure(SizeF size, float scale, WindowState state = WindowState.Normal)
    {
        ThrowIfDisposed();
        _size = size;
        QueueConfiguration(size, scale, state, SystemTitleBar);
    }

    /// <summary>Injects the window gaining or losing activation.</summary>
    public void Activate(bool active, HeadlessWindow? recipient = null)
    {
        ThrowIfDisposed();
        Platform.Enqueue(new HeadlessEvent(HeadlessEventKind.ActivationChanged, this)
        {
            Flag = active,
            ActivationRecipient = active ? null : recipient,
        });
    }

    /// <summary>Injects a close request, as from the window's close button.</summary>
    public void RequestClose()
    {
        ThrowIfDisposed();
        Platform.Enqueue(new HeadlessEvent(HeadlessEventKind.CloseRequested, this));
    }

    /// <inheritdoc/>
    public Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveMove(InputOrigin origin)
    {
        ThrowIfDisposed();
        if (!Platform.IsCurrentOrigin(origin, this, OriginUse.HeldPointerPress))
        {
            return new(new PlatformException("The request does not come from a live press on this window."));
        }

        MoveCount++;
        return new(default(ValueTask<Result<PlatformException>>));
    }

    /// <inheritdoc/>
    /// <summary>Records a window menu request with a live press or key origin, as a system showing its menu would.</summary>
    public Result<PlatformException> ShowSystemMenu(PointF position, InputOrigin origin)
    {
        ThrowIfDisposed();
        if (!Platform.IsCurrentOrigin(origin, this, OriginUse.WindowMenu))
        {
            return new Result<PlatformException>(new PlatformException("The request does not come from a live press or key."));
        }

        LastSystemMenu = position;
        return default;
    }

    /// <summary>Gets where the window menu was last shown, in surface coordinates, or null.</summary>
    public PointF? LastSystemMenu { get; private set; }

    public Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveResize(Edges edges, InputOrigin origin)
    {
        ThrowIfDisposed();
        if (!Platform.IsCurrentOrigin(origin, this, OriginUse.HeldPointerPress))
        {
            return new(new PlatformException("The request does not come from a live press on this window."));
        }

        LastResizeEdges = edges;
        return new(default(ValueTask<Result<PlatformException>>));
    }

    /// <inheritdoc/>
    public void SetModalBlocked(bool blocked)
    {
        ThrowIfDisposed();
        IsModalBlocked = blocked;
    }

    /// <inheritdoc/>
    public void SetModal(bool modal)
    {
        ThrowIfDisposed();
        if (ModalFailure?.Invoke(modal) is { } failure)
        {
            // A system refusing the mark, as a test sets up.
            throw failure;
        }

        IsModal = modal;
    }

    /// <summary>
    /// Gets or sets what decides whether <see cref="SetModal"/> fails, as a failing system would: given the mark asked for,
    /// it returns the exception to throw, or null to succeed.
    /// </summary>
    public Func<bool, Exception?>? ModalFailure { get; set; }

    // Section 12: the maximum applies first and the minimum last, so when the two conflict the minimum wins.
    private SizeF Clamp(SizeF size)
    {
        var width = MaximumSize.Width > 0 ? MathF.Min(size.Width, MaximumSize.Width) : size.Width;
        var height = MaximumSize.Height > 0 ? MathF.Min(size.Height, MaximumSize.Height) : size.Height;
        return new SizeF(MathF.Max(width, MinimumSize.Width), MathF.Max(height, MinimumSize.Height));
    }
}
