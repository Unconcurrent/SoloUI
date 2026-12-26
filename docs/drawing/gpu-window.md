# GPUWindow and desktop OpenGL

Use `GPUWindow` to draw one animated 3D viewport beneath ordinary SoloUI controls. It owns the desktop OpenGL context and a `ThreeJSView` property. Controls retain their usual layout, events and CPU painting. SoloUI uploads changed control pixels and composites them over the scene on the GPU. Opaque controls cover the scene.

## Run a first scene

Create a .NET 10 desktop console project with a reference to SoloUI and replace Program.cs with this file. The window shows a spinning blue cube. The button switches display synchronization while the cube keeps rotating.

```csharp
using System;
using SoloUI;
using SoloUI.Controls;
using T = SoloUI.Three;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var app = new Application();
        using var window = new GPUWindow
        {
            Title = "SoloUI cube", Size = new(960, 640), VSync = true
        };
        var pacing = new Button
        {
            Text = "VSync", Location = new(16, 16), Size = new(144, 40)
        };
        pacing.Click += (_, _) =>
        {
            window.VSync = !window.VSync;
            pacing.Text = window.VSync ? "VSync" : "Unlimited";
            return default;
        };
        window.Controls.Add(pacing);

        var scene = new T.Scene();
        var camera = new T.PerspectiveCamera(45, 1, .1, 100);
        camera.Position.Z = 5;
        var cameraStatus = new Label { Text = "Camera zoom 1.00", Location = new(16, 64), Size = new(150, 32) };
        window.Controls.Add(cameraStatus);
        var cube = new T.Mesh(new T.BoxGeometry(2, 2, 2),
            new T.MeshStandardMaterial { Color = 0x4294ff, Roughness = .45 });
        var key = new T.DirectionalLight(0xfff0da, 3);
        key.Position.Set(3, 4, 5);
        scene.Add(cube, key, key.Target, new T.AmbientLight(0xffffff, .3));

        var view = window.ThreeJSView;
        view.Scene = scene;
        view.Camera = camera;
        view.BeforeLayout = () => cameraStatus.Text = $"Camera zoom {camera.Zoom:0.00}";
        view.BeforeRender = frame =>
        {
            cube.Rotation.Y += frame.DeltaTime;
            cube.Rotation.X = .35;
            return default;
        };

        var result = app.Run(window);
        if (!result.IsSuccess) throw result.Error;
    }
}
```

Run `dotnet run -c Release`. The application runs on the UI thread. Windows needs an STA entry point and macOS needs the process main thread. See [SoloUI.Three](three.md) for meshes, materials and explicit rendering.

## Choose the viewport

The view fills the client area by default. For a fixed rectangle set `view.Dock = Edges.None` and `view.Bounds = new(180, 12, 640, 400)`. Bounds use logical units relative to the client. To reserve a sidebar while stretching with the window, set `view.Dock = Edges.Top | Edges.Right | Edges.Bottom` and `view.Bounds = new(180, 0, 0, 0)`. SoloUI clips to the client and skips the scene callback for an empty rectangle.

`GPUFrame.Viewport` is the physical pixel rectangle measured from the top left of the window. `GLViewport` uses the lower left, as required by OpenGL. For window-relative pointer input multiply each logical coordinate by `frame.Scale`, subtract the viewport origin and reject points outside it. A raycaster takes normalized device coordinates `(2*x/width - 1, 1 - 2*y/height)`. SoloUI updates the aspect and projection of a perspective camera when the viewport changes. Update an orthographic camera's bounds yourself.

Use `ThreeJSView.BeforeLayout` when current scene or camera state determines control content or placement. It runs on the UI thread before layout and control painting, including frame attempts that can reuse the existing overlay. The graphics context is not current. A frame discarded before presentation can try again, so derive the same UI state safely on repeated calls. Keep scene drawing and animation in `BeforeRender`.

## Frame pacing and resource ownership

The view draws continuously while the window can present. `TargetFPS` is a software limit. Zero removes that limit. `VSync` independently requests display synchronization. Both default to off. The compositor or driver may still cap presentation. `DeltaTime` measures seconds between frame starts. The first value is zero. `Number` starts at zero. `UploadedPixels` counts control pixels transferred this frame.

SoloUI makes the context current, clears the window, sets the viewport and scissor, then calls `BeforeRender`. If both `Scene` and `Camera` are set, it renders them after the callback. For custom passes leave `Scene` unset and draw in the callback. Restore the framebuffer, viewport and scissor after any offscreen work. The control overlay is drawn last.

Create context-bound resources in the first callback and dispose them in `ThreeJSView.Releasing` while that context is current. Both callbacks must return completed `ValueTask` values. Finish asynchronous loading outside the callbacks. To open another GPU window use `app.Dispatcher.Post` and check the result of `Show()` there. A synchronous attempt to open a GPU window inside a graphics callback returns a failed result with a `PlatformException`. Closing another GPU window synchronously restores the caller's enclosing SoloUI context.

For a control that needs a GPU-generated bitmap on demand, call `GPUWindow.WithGraphicsContext(state, render)` on the UI thread from its paint path. Pass a prepared state value and a static function that creates the bitmap; cache the result so the call occurs only for a visible cache miss. Use `Canvas.PixelSize(destination)` to create it at the exact physical dimensions that `DrawImage` will use for that logical destination. This avoids an extra resampling step when fractional placement and scale affect the snapped edges. SoloUI makes this window's context current for the synchronous function and returns its result before painting continues. Render to your own target and restore the GL state you change. Do not pump an event loop, mutate controls or switch contexts inside the function. The method restores an enclosing live SoloUI GPU context, including when the function throws. With no enclosing SoloUI context, this window's context can remain current. It does not save or restore an external native context. A null callback throws `ArgumentNullException`, a disposed window throws `ObjectDisposedException`, and a call outside the window's UI thread or without a live context throws `InvalidOperationException`.

```csharp
private static Bitmap RenderOnMiss(
    GPUWindow window, Canvas canvas, System.Drawing.RectangleF destination,
    Func<System.Drawing.Size, Bitmap> render)
    => window.WithGraphicsContext(
        (Render: render, Size: canvas.PixelSize(destination)),
        static request => request.Render(request.Size));
```

The supplied `render` function performs the synchronous OpenGL work using the requested pixel size and returns the completed bitmap. Call `RenderOnMiss` only after a cache miss, then draw or cache the result after the callback returns.

For locally painted controls that move over the scene, a custom control may override `RetainOnMove` to let the window move one cached subtree as a whole-physical-pixel image. Use it only when the drawing is self-contained and independent of the control's position. Invalidate when content changes. Theme, scale, font, size and child-layout changes rebuild the image. The window retains at most one moving subtree; other controls use ordinary painting.

```csharp
internal sealed class MovingBadge : PaintBox
{
    protected override bool RetainOnMove => true;
}
```

## Pictures

`Capture` takes the next frame as an encoded PNG, with the controls over the scene, and hands it over on the UI thread once that frame has been shown.

## Platform requirements

Use a desktop driver with OpenGL 4.1 core support. Windows uses WGL, macOS uses AppKit and NSOpenGLContext, Linux uses EGL with native Wayland or XCB. Linux needs `libEGL.so.1`, plus `libwayland-egl.so.1` for Wayland or an EGL implementation supporting the XCB platform for X11. Check the window creation result for a driver or backend failure.

For WebAssembly and headless controls use `Window`. Browser applications mount ordinary SoloUI surfaces in the page. GPUWindow requires a desktop graphics surface.
