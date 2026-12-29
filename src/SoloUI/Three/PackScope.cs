using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>Reads pixels into tightly packed memory and then restores the caller's pack state.</summary>
internal readonly ref struct PackScope
{
    private readonly int _stride;
    private readonly int _align;
    private readonly int _skipX;
    private readonly int _skipY;
    private readonly int _buffer;

    public PackScope()
    {
        GL.GetInteger(GetPName.PackRowLength, out _stride);
        GL.GetInteger(GetPName.PackAlignment, out _align);
        GL.GetInteger(GetPName.PackSkipPixels, out _skipX);
        GL.GetInteger(GetPName.PackSkipRows, out _skipY);
        GL.GetInteger(GetPName.PixelPackBufferBinding, out _buffer);
        Apply(0, 0, 4, 0, 0);
    }

    public void Dispose() => Apply(_buffer, _stride, _align, _skipX, _skipY);

    private static void Apply(int buffer, int stride, int align, int skipX, int skipY)
    {
        GL.BindBuffer(BufferTarget.PixelPackBuffer, buffer);
        GL.PixelStore(PixelStoreParameter.PackRowLength, stride);
        GL.PixelStore(PixelStoreParameter.PackAlignment, align);
        GL.PixelStore(PixelStoreParameter.PackSkipPixels, skipX);
        GL.PixelStore(PixelStoreParameter.PackSkipRows, skipY);
    }
}
