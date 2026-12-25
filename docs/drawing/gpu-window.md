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
        var cube = new T.Mesh(new T.BoxGeometry(2, 2, 2),
            new T.MeshStandardMaterial { Color = 0x4294ff, Roughness = .45 });
        var key = new T.DirectionalLight(0xfff0da, 3);
        key.Position.Set(3, 4, 5);
        scene.Add(cube, key, key.Target, new T.AmbientLight(0xffffff, .3));

        var view = window.ThreeJSView;
        view.Scene = scene;
        view.Camera = camera;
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

## Frame pacing and resource ownership

The view draws continuously while the window can present. `TargetFPS` is a software limit. Zero removes that limit. `VSync` independently requests display synchronization. Both default to off. The compositor or driver may still cap presentation. `DeltaTime` measures seconds between frame starts. The first value is zero. `Number` starts at zero. `UploadedPixels` counts control pixels transferred this frame.

SoloUI makes the context current, clears the window, sets the viewport and scissor, then calls `BeforeRender`. If both `Scene` and `Camera` are set, it renders them after the callback. For custom passes leave `Scene` unset and draw in the callback. Restore the framebuffer, viewport and scissor after any offscreen work. The control overlay is drawn last.

Create context-bound resources in the first callback and dispose them in `ThreeJSView.Releasing` while that context is current. Both callbacks must return completed `ValueTask` values. Finish asynchronous loading outside the callbacks. To open another GPU window use `app.Dispatcher.Post` and check the result of `Show()` there. A synchronous attempt to open a GPU window inside a graphics callback returns a failed result with a `PlatformException`. Closing another GPU window synchronously restores the caller's context.

## Pictures

`Capture` takes the next frame as an encoded PNG, with the controls over the scene, and hands it over on the UI thread once that frame has been shown.

## Platform requirements

Use a desktop driver with OpenGL 4.1 core support. Windows uses WGL, macOS uses AppKit and NSOpenGLContext, Linux uses EGL with native Wayland or XCB. Linux needs `libEGL.so.1`, plus `libwayland-egl.so.1` for Wayland or an EGL implementation supporting the XCB platform for X11. Check the window creation result for a driver or backend failure.

For WebAssembly and headless controls use `Window`. Browser applications mount ordinary SoloUI surfaces in the page. GPUWindow requires a desktop graphics surface.
