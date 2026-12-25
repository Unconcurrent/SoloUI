using System.Drawing;
using SoloUI.Platform.Headless;

namespace SoloUI.Inspection;

/// <summary>A supported in-memory application with virtual time and the ordinary SoloUI rendering and input pipeline.</summary>
/// <remarks>Use and dispose on its creating thread. It never creates native windows or starts background workers.</remarks>
public sealed class HeadlessApplication : IDisposable
{
    private readonly HeadlessPlatform _platform = new();
    private bool _disposed;

    /// <summary>Starts an in-memory application on the calling thread.</summary>
    public HeadlessApplication() : this(null) { }

    /// <summary>Configures an in-memory application, for example with its own fonts, and starts it on the calling thread.</summary>
    /// <param name="configure">Called before the application starts.</param>
    public HeadlessApplication(Action<Application>? configure)
    {
        Application = new Application(_platform);
        configure?.Invoke(Application);
        Application.BeginRunning(testScope: true);
        Inspector = new InspectorSession(Application, Pump);
    }

    /// <summary>Gets the application used to construct ordinary consumer windows.</summary>
    public Application Application { get; }
    /// <summary>Gets the shared inspector for state, edits, capture and simulated input.</summary>
    public InspectorSession Inspector { get; }
    /// <summary>Gets the virtual time provider.</summary>
    public TimeProvider Time => _platform.Clock;

    /// <summary>Shows a caller-owned window at the requested viewport and scale.</summary>
    /// <param name="window">The window.</param>
    /// <param name="viewport">The logical viewport.</param>
    /// <param name="scale">The physical pixels per logical unit.</param>
    public void Show(Window window, SizeF viewport, float scale = 1)
    {
        VerifyViewport(viewport, scale);
        window.Show();
        Resize(window, viewport, scale);
        Surface(window).Activate(true);
        Pump();
    }

    /// <summary>Changes the confirmed viewport and scale without recreating controls.</summary>
    /// <param name="window">The shown window.</param>
    /// <param name="viewport">The logical viewport.</param>
    /// <param name="scale">The physical pixels per logical unit.</param>
    public void Resize(Window window, SizeF viewport, float scale = 1)
    {
        VerifyViewport(viewport, scale);
        Surface(window).Configure(viewport, scale);
        Pump();
    }

    /// <summary>Runs queued input, layout, paint and presentation until no current work remains.</summary>
    public void Pump()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Application.ThrowIfNotOwningThread();
        Application.RunUntilIdle(() => _platform.PendingEventCount != 0);
    }

    /// <summary>Advances virtual time and runs work due at that instant.</summary>
    /// <param name="duration">The nonnegative duration.</param>
    public void Advance(TimeSpan duration)
    {
        Application.ThrowIfNotOwningThread();
        _platform.Clock.Advance(duration);
        Pump();
    }

    /// <summary>Runs a pending operation with a virtual deadline, without sleeping or waiting on wall time.</summary>
    /// <typeparam name="T">The operation result.</typeparam>
    /// <param name="operation">The pending operation.</param>
    /// <param name="timeout">The maximum virtual duration.</param>
    /// <returns>The completed result.</returns>
    /// <exception cref="TimeoutException">The operation did not finish before the deadline.</exception>
    public async ValueTask<T> CompleteAsync<T>(ValueTask<T> operation, TimeSpan timeout)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(timeout, TimeSpan.Zero);
        var task = operation.AsTask();
        Pump();
        var deadline = _platform.Clock.GetUtcNow() + timeout;
        while (!task.IsCompleted && _platform.Clock.GetUtcNow() < deadline)
        {
            var remaining = deadline - _platform.Clock.GetUtcNow();
            Advance(remaining < TimeSpan.FromMilliseconds(10) ? remaining : TimeSpan.FromMilliseconds(10));
        }
        if (!task.IsCompleted) { throw new TimeoutException("The operation exceeded its virtual deadline."); }
        return await task;
    }

    /// <summary>Retires the inspector, application and in-memory platform.</summary>
    public void Dispose()
    {
        if (_disposed) { return; }
        Application.ThrowIfNotOwningThread();
        _disposed = true;
        try { Inspector.Dispose(); }
        finally
        {
            try { Application.EndRunning(); }
            finally
            {
                try { Application.Dispose(); }
                finally { _platform.Dispose(); }
            }
        }
    }

    private HeadlessWindow Surface(Window window) =>
        window.Host is { Application: var app, Surface: HeadlessWindow surface } && ReferenceEquals(app, Application)
            ? surface : throw new ArgumentException("The window is not shown in this application.", nameof(window));

    private static void VerifyViewport(SizeF viewport, float scale)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);
        if (!float.IsFinite(scale) || !float.IsFinite(viewport.Width) || !float.IsFinite(viewport.Height) ||
            viewport.Width <= 0 || viewport.Height <= 0)
        { throw new ArgumentOutOfRangeException(nameof(viewport), "The viewport and scale must be positive and finite."); }
    }
}
