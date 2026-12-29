using System.Drawing;

namespace SoloUI;

/// <summary>A desktop window with one continuous OpenGL 4.1 viewport beneath its controls.</summary>
public class GPUWindow : Window
{
    /// <summary>Describes the window for the SoloUI designer.</summary>
    public static new DesignTable<GPUWindow> DesignInfo { get; } =
        DesignTable.Extend<GPUWindow>(Window.DesignInfo, static () => new GPUWindow())
            .CodeOnly(nameof(TargetFPS), "The application selects frame pacing according to its scene and display.")
            .CodeOnly(nameof(VSync), "Synchronization is selected at runtime by the application.").Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets the position and draw callback of the window's scene.</summary>
    public ThreeJSView ThreeJSView { get; } = new();

    /// <summary>Gets or sets the frame rate limit. Zero leaves pacing to the display and driver.</summary>
    public int TargetFPS
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            VerifyMutable();
            field = value;
            if (Host?.Graphics is { } graphics) { graphics.NextFrame = 0; }
        }
    }

    /// <summary>Gets or sets whether to synchronize presentation to the display in addition to any FPS limit.</summary>
    public bool VSync
    {
        get;
        set
        {
            VerifyMutable();
            field = value;
            if (Host?.Graphics is { } graphics) { graphics.NextFrame = 0; }
        }
    }

    /// <summary>Runs a synchronous function with this window's OpenGL context current and returns its result.</summary>
    /// <remarks>
    /// Use this on the UI thread when painting needs a GPU resource immediately, for example a new thumbnail.
    /// Render to your own target. Restore any graphics state you change in a nested call. Do not run an event loop
    /// or modify the controls during painting. This does not present a frame or invoke the scene callbacks.
    /// SoloUI restores an enclosing live SoloUI context on exit, even if the function throws. Otherwise this window's
    /// context may remain current. SoloUI does not save or restore external graphics contexts. The function must not
    /// switch contexts outside SoloUI.
    /// </remarks>
    /// <typeparam name="TState">The input for the function.</typeparam>
    /// <typeparam name="TResult">The completed result, independent of the current context.</typeparam>
    /// <param name="state">The input to pass to the function.</param>
    /// <param name="render">The function to run in this window's context.</param>
    /// <returns>The value returned by the function.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="render"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The window is disposing or disposed.</exception>
    /// <exception cref="InvalidOperationException">The window has no live context or the caller is on another thread.</exception>
    public TResult WithGraphicsContext<TState, TResult>(TState state, Func<TState, TResult> render)
    {
        ArgumentNullException.ThrowIfNull(render);
        VerifyMutable();
        var display = Host?.Graphics ?? throw new InvalidOperationException("The GPU window has no graphics context.");
        return display.WithContext(state, render);
    }

    /// <summary>Takes a PNG picture of the next frame, the scene with the controls over it.</summary>
    /// <param name="taken">Receives the encoded picture on the UI thread after the frame has been shown.</param>
    public void Capture(Action<byte[]> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        VerifyMutable();
        Picture += taken;
    }

    /// <summary>Captures the next composited frame without encoding it on the UI thread.</summary>
    /// <param name="taken">Runs on the UI thread after presentation. The recipient owns the bitmap and
    /// must dispose it. It may transfer the bitmap to a worker for encoding or processing.</param>
    public void CapturePixels(Action<Drawing.Bitmap> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        VerifyMutable();
        PixelsTaken += taken;
    }

    /// <summary>Composites the next scene with the controls as last presented.
    /// Changes to the controls can appear immediately without entering the capture.</summary>
    /// <param name="taken">Runs after presentation. Dispose the returned bitmap.
    /// Receives null if no previous overlay of the same size is available.</param>
    public void CaptureBeforeChanges(Action<Drawing.Bitmap?> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        VerifyMutable();
        BeforeChanges += taken;
    }

    internal Action<Drawing.Bitmap?>? BeforeChanges { get; set; }
    internal Action<Drawing.Bitmap>? PixelsTaken { get; set; }
    internal Action<byte[]>? Picture { get; set; }

    internal override void PaintClientMaterial(in PaintContext context, WindowBackdrop backdrop)
    {
        // The ordinary window background would cover the scene. The compositor clears outside the viewport.
    }
}

/// <summary>Defines a viewport in logical units relative to the client area.</summary>
public sealed class ThreeJSView
{
    internal ThreeJSView() { }

    /// <summary>Gets or sets the scene associated with this viewport.</summary>
    public Three.Scene? Scene { get; set; }

    /// <summary>Gets or sets the viewing camera.</summary>
    public Three.Camera? Camera { get; set; }

    /// <summary>Gets or sets the viewport position and size when docking is disabled.</summary>
    public RectangleF Bounds { get; set; }

    /// <summary>Gets or sets the edges that stretch the viewport. Defaults to filling the client.</summary>
    public Edges Dock { get; set; } = Edges.Fill;

    /// <summary>Runs on the UI thread before layout and painting, to settle controls over the next scene.</summary>
    /// <remarks>
    /// WindowFrame.RunGpu calls this once per frame attempt, including attempts that can reuse the current overlay.
    /// The CPU overlay may be prepared while waiting for the display and sampled again at presentation.
    /// A discarded frame can also be retried. Advance animation in BeforeRender, once per draw.
    /// This callback does not require a current graphics context.
    /// </remarks>
    public Action? BeforeLayout { get; set; }

    /// <summary>Runs synchronously with the window context current. Return a completed value task.</summary>
    public Func<GPUFrame, ValueTask>? BeforeRender { get; set; }

    /// <summary>Called with the context current before the native surface closes. Must complete synchronously.</summary>
    public Func<ValueTask>? Releasing { get; set; }

    internal RectangleF Arrange(RectangleF client)
    {
        var rect = Bounds;
        if ((Dock & Edges.Left) != 0) { rect.X = 0; }
        if ((Dock & Edges.Top) != 0) { rect.Y = 0; }
        if ((Dock & Edges.Right) != 0) { rect.Width = client.Width - rect.X; }
        if ((Dock & Edges.Bottom) != 0) { rect.Height = client.Height - rect.Y; }
        rect.Offset(client.Location);
        return RectangleF.Intersect(client, rect);
    }
}

/// <summary>Physical viewport coordinates, scale and elapsed seconds for a draw.</summary>
public readonly record struct GPUFrame(Rectangle Viewport, float Scale, double DeltaTime, long Number)
{
    /// <summary>Gets the physical viewport with origin at the lower left for OpenGL.</summary>
    public Rectangle GLViewport { get; internal init; }

    /// <summary>Gets the number of overlay pixels transferred for this frame.</summary>
    public long UploadedPixels { get; internal init; }
}
