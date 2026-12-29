using System.Drawing;
using OpenTK.Graphics.OpenGL4;
using SoloUI.Inspection;
using SoloUI.Three;

namespace SoloUI.Platform;

internal sealed class GPUDisplay : IDisposable
{
    private const string _overlay = """
        #version 410 core
        uniform sampler2D image;
        out vec4 color;
        void main() {
            ivec2 p = ivec2(gl_FragCoord.xy);
            color = texelFetch(image, ivec2(p.x, textureSize(image, 0).y - 1 - p.y), 0);
        }
        """;
    private readonly GPUWindow _window;
    private readonly GLSurface _surface;
    private readonly FullscreenPass _pass;
    private WebGLRenderer? _renderer;
    private readonly int _texture;
    private bool? _vSync;
    private long _previous;
    private long _number;
    private Size _size;
    private bool _disposed;
    private bool _released;

    // Closing another GPU window inside a callback must restore the caller’s context.
    [ThreadStatic]
    private static GPUDisplay? _active;

    private readonly ref struct ContextScope
    {
        private readonly GPUDisplay? _previous;

        internal ContextScope(GPUDisplay owner)
        {
            _previous = _active;
            _active = owner;
        }

        public void Dispose()
        {
            _active = _previous;
            if (_previous is { _released: false }) { _previous._surface.MakeCurrent(_previous.DrawableSize); }
        }
    }

    private Size DrawableSize => _size.IsEmpty ? new Size(1, 1) : _size;

    internal static bool IsActive => _active is not null;

    internal GPUDisplay(GPUWindow window, IGraphicsWindow native)
    {
        _window = window;
        _surface = native.OpenGraphics();
        try
        {
            _pass = new FullscreenPass(_overlay);
            _texture = GL.GenTexture();
        }
        catch
        {
            _surface.Dispose();
            throw;
        }
    }

    internal long NextFrame { get; set; }

    internal TResult WithContext<TState, TResult>(TState state, Func<TState, TResult> render)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_active == this) { return render(state); }
        using var scope = new ContextScope(this);
        _surface.MakeCurrent(DrawableSize);
        return render(state);
    }

    internal void Present(WindowHost host, PresentationTracker tracker, ReadOnlySpan<byte> image)
    {
        var clock = host.Application.Time;
        long now = clock.GetTimestamp();
        double dt = _previous == 0 ? 0 : clock.GetElapsedTime(_previous, now).TotalSeconds;
        _previous = now;
        NextFrame = _window.TargetFPS == 0 ? now : now + clock.TimestampFrequency / _window.TargetFPS;
        var size = tracker.PixelSize;
        using var scope = new ContextScope(this);
        _surface.MakeCurrent(size);
        var earlier = _window.BeforeChanges;
        _window.BeforeChanges = null;
        byte[]? overlay = null;
        if (earlier is not null && size == _size && !size.IsEmpty)
        {
            overlay = new byte[Drawing.Bitmap.GetPixelLength(size.Width, size.Height)];
            GL.ActiveTexture(TextureUnit.Texture0);
            GL.BindTexture(TextureTarget.Texture2D, _texture);
            using var pack = new PackScope();
            GL.GetTexImage(TextureTarget.Texture2D, 0, PixelFormat.Bgra, PixelType.UnsignedByte, overlay);
        }
        long uploaded = Upload(size, tracker.PendingDamage(0), image);
        var view = _window.ThreeJSView;
        var box = view.Arrange(_window.ClientContentBounds);
        float scale = host.Configuration.Scale;
        int Pixel(float x) => (int)MathF.Round(x * scale);
        var area = Rectangle.FromLTRB(Pixel(box.Left), Pixel(box.Top), Pixel(box.Right), Pixel(box.Bottom));
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        GL.Disable(EnableCap.ScissorTest);
        GL.Disable(EnableCap.FramebufferSrgb);
        GL.DepthMask(true);
        GL.ClearColor(0, 0, 0, 1);
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        if (area.Width > 0 && area.Height > 0)
        {
            GL.Enable(EnableCap.ScissorTest);
            GL.Scissor(area.X, size.Height - area.Bottom, area.Width, area.Height);
            GL.Viewport(area.X, size.Height - area.Bottom, area.Width, area.Height);
            var frame = new GPUFrame(area, scale, dt, _number++)
            {
                GLViewport = new Rectangle(area.X, size.Height - area.Bottom, area.Width, area.Height),
                UploadedPixels = uploaded
            };
            if (view.Camera is PerspectiveCamera lens && lens.Aspect != (double)area.Width / area.Height)
            {
                lens.Aspect = (double)area.Width / area.Height;
                lens.UpdateProjectionMatrix();
            }
            if (view.BeforeRender is { } draw) { SynchronousEvent.Consume(draw(frame)); }
            if (_disposed) { return; }
            if (view.Scene is { } scene && view.Camera is { } camera)
            {
                (_renderer ??= new WebGLRenderer()).Render(scene, camera);
            }
        }
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        GL.Disable(EnableCap.ScissorTest);
        GL.Disable(EnableCap.FramebufferSrgb);
        GL.Disable(EnableCap.DepthTest);
        GL.Disable(EnableCap.CullFace);
        GL.Viewport(0, 0, size.Width, size.Height);
        GL.Enable(EnableCap.Blend);
        GL.BlendEquation(BlendEquationMode.FuncAdd);
        GL.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, _texture);
        Drawing.Bitmap? background = null;
        Drawing.Bitmap? picture = null;
        try
        {
            if (overlay is not null) { background = Capture(size); }
            _pass.Draw();
            GL.Disable(EnableCap.Blend);
            if (_window.Picture is not null || _window.PixelsTaken is not null) { picture = Capture(size); }
            if (_vSync != _window.VSync)
            {
                _surface.SetVSync(_window.VSync);
                _vSync = _window.VSync;
            }
            _surface.Swap();
            tracker.MarkPresented(0);
            DeliverCaptures(host.Application.Boundary, earlier, ref background, overlay, ref picture);
        }
        finally
        {
            background?.Dispose();
            picture?.Dispose();
        }
    }

    private void DeliverCaptures(EventBoundary boundary, Action<Drawing.Bitmap?>? earlier, ref Drawing.Bitmap? background,
        ReadOnlySpan<byte> overlay, ref Drawing.Bitmap? picture)
    {
        // Taken before any receiver runs: a receiver may ask for another capture, which belongs to the next frame.
        var taken = _window.Picture;
        var pixels = _window.PixelsTaken;
        _window.Picture = null;
        _window.PixelsTaken = null;
        if (background is not null && earlier is not null)
        {
            Drawing.PixelOperations.BlendPixels(background.WritablePixels, overlay);
            Deliver(boundary, ref background, earlier);
        }
        else
        {
            foreach (var receive in Delegate.EnumerateInvocationList(earlier))
            {
                boundary.Run(new PostedWork(() => receive(null)));
            }
        }
        if (taken is not null && picture is not null)
        {
            byte[] png = InspectorPng.Encode(picture.Width, picture.Height, picture.Pixels);
            foreach (var receive in Delegate.EnumerateInvocationList(taken))
            {
                boundary.Run(new PostedWork(() => receive(png)));
            }
        }
        if (pixels is not null) { Deliver(boundary, ref picture, pixels); }
    }

    // Each receiver owns its bitmap and may dispose it at once or pass it to another thread, even if it then throws.
    private static void Deliver(EventBoundary boundary, ref Drawing.Bitmap? picture, Action<Drawing.Bitmap> receivers)
    {
        if (picture is not { } image) { return; }
        int left = receivers.GetInvocationList().Length;
        foreach (var receive in Delegate.EnumerateInvocationList(receivers))
        {
            bool last = --left == 0;
            var owned = last ? image : new Drawing.Bitmap(image.Width, image.Height, image.Pixels);
            if (last) { picture = null; }
            boundary.Run(new PostedWork(() => receive(owned)));
        }
    }

    private static Drawing.Bitmap Capture(Size size)
    {
        int stride = size.Width * 4;
        byte[] rows = new byte[checked(stride * size.Height)];
        GL.GetInteger(GetPName.ReadBuffer, out int source);
        using (new PackScope())
        {
            GL.ReadBuffer(ReadBufferMode.Back);
            GL.ReadPixels(0, 0, size.Width, size.Height, PixelFormat.Bgra, PixelType.UnsignedByte, rows);
            GL.ReadBuffer((ReadBufferMode)source);
        }
        var image = new Drawing.Bitmap(size.Width, size.Height);
        var picture = image.WritablePixels;
        for (int y = 0; y < size.Height; y++)
        {
            rows.AsSpan((size.Height - 1 - y) * stride, stride).CopyTo(picture[(y * stride)..]);
        }
        for (int i = 3; i < picture.Length; i += 4) { picture[i] = 255; }
        return image;
    }

    private unsafe long Upload(Size size, ReadOnlySpan<Rectangle> damage, ReadOnlySpan<byte> image)
    {
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, _texture);
        if (_size != size)
        {
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, size.Width, size.Height, 0,
                PixelFormat.Bgra, PixelType.UnsignedByte, 0);
            _size = size;
        }
        if (damage.IsEmpty) { return 0; }
        long uploaded = 0;
        GL.PixelStore(PixelStoreParameter.UnpackAlignment, 4);
        GL.PixelStore(PixelStoreParameter.UnpackRowLength, size.Width);
        fixed (byte* source = image)
        {
            foreach (var rect in damage)
            {
                uploaded += (long)rect.Width * rect.Height;
                nint start = (nint)(source + 4 * (rect.Y * size.Width + rect.X));
                GL.TexSubImage2D(TextureTarget.Texture2D, 0, rect.X, rect.Y, rect.Width, rect.Height,
                    PixelFormat.Bgra, PixelType.UnsignedByte, start);
            }
        }
        GL.PixelStore(PixelStoreParameter.UnpackRowLength, 0);
        return uploaded;
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        using var scope = new ContextScope(this);
        try
        {
            _surface.MakeCurrent(DrawableSize);
            if (_window.ThreeJSView.Releasing is { } release) { SynchronousEvent.Consume(release()); }
        }
        finally
        {
            _released = true;
            _renderer?.Dispose();
            _pass.Dispose();
            GL.DeleteTexture(_texture);
            _surface.Dispose();
        }
    }
}
