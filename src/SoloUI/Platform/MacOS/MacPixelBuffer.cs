using System.Drawing;
using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed class MacPixelBuffer : IDisposable
{
    private const uint _readOnly = 1;
    private uint _lockOptions;
    private bool _locked;
    private Size _size;

    internal nint Surface { get; private set; }
    internal int Generation { get; private set; }
    internal bool InUse => Surface != 0 && MacIOSurface.IsInUse(Surface) != 0;

    internal bool Create(Size size, int generation, nint colorSpace)
    {
        Dispose();
        Surface = MacIOSurface.Create(size, colorSpace);
        if (Surface == 0) { return false; }
        Generation = generation;
        _size = size;
        return true;
    }

    internal bool TryLock(bool readOnly, out RasterPixels pixels)
    {
        pixels = default;
        if (_locked || Surface == 0) { return false; }
        uint options = readOnly ? _readOnly : 0;
        if (MacIOSurface.Lock(Surface, options, 0) != 0) { return false; }
        _locked = true;
        _lockOptions = options;

        nint address = MacIOSurface.BaseAddress(Surface);
        nuint stride = MacIOSurface.BytesPerRow(Surface);
        if (address == 0 || stride < (nuint)_size.Width * 4 || stride > (nuint)(int.MaxValue / _size.Height)
            || stride * (nuint)_size.Height > MacIOSurface.AllocationSize(Surface))
        {
            if (!Unlock()) { Generation = 0; }
            return false;
        }

        pixels = new RasterPixels(address, _size, (int)stride);
        return true;
    }

    internal bool Unlock()
    {
        if (!_locked) { return true; }
        _locked = false;
        if (MacIOSurface.Unlock(Surface, _lockOptions, 0) == 0) { return true; }
        Generation = 0;
        return false;
    }

    public void Dispose()
    {
        if (Surface == 0) { return; }
        Unlock();
        MacGraphics.Release(Surface);
        Surface = 0;
        Generation = 0;
    }
}

internal static partial class MacIOSurface
{
    private const string _library = "/System/Library/Frameworks/IOSurface.framework/IOSurface";
    private const nuint _bgra = 0x42475241;

    internal static nint Create(Size size, nint colorSpace)
    {
        using var pool = new MacAutoreleasePool();
        nint properties = Get(Class("NSMutableDictionary"), Selector("dictionary"));
        AddNumber(properties, "IOSurfaceWidth", (nuint)size.Width);
        AddNumber(properties, "IOSurfaceHeight", (nuint)size.Height);
        AddNumber(properties, "IOSurfaceBytesPerElement", 4);
        AddNumber(properties, "IOSurfacePixelFormat", _bgra);
        nint surface = CreateSurface(properties);
        if (surface == 0) { return 0; }
        nint profile = MacGraphics.CopyColorSpaceName(colorSpace);
        if (profile == 0) { profile = MacGraphics.CopyColorSpaceProfile(colorSpace); }
        if (profile != 0)
        {
            using var key = new MacString("IOSurfaceColorSpace");
            SetValue(surface, key.Handle, profile);
            MacGraphics.Release(profile);
        }
        return surface;
    }

    private static void AddNumber(nint dictionary, ReadOnlySpan<char> name, nuint value)
    {
        using var key = new MacString(name);
        nint number = Get(Class("NSNumber"), Selector("numberWithUnsignedLongLong:"), value);
        Send(dictionary, Selector("setObject:forKey:"), number, key.Handle);
    }

    [LibraryImport(_library, EntryPoint = "IOSurfaceCreate")]
    private static partial nint CreateSurface(nint properties);
    [LibraryImport(_library, EntryPoint = "IOSurfaceSetValue")]
    private static partial void SetValue(nint surface, nint key, nint value);
    [LibraryImport(_library, EntryPoint = "IOSurfaceIsInUse")]
    internal static partial byte IsInUse(nint surface);
    [LibraryImport(_library, EntryPoint = "IOSurfaceLock")]
    internal static partial int Lock(nint surface, uint options, nint seed);
    [LibraryImport(_library, EntryPoint = "IOSurfaceUnlock")]
    internal static partial int Unlock(nint surface, uint options, nint seed);
    [LibraryImport(_library, EntryPoint = "IOSurfaceGetBaseAddress")]
    internal static partial nint BaseAddress(nint surface);
    [LibraryImport(_library, EntryPoint = "IOSurfaceGetBytesPerRow")]
    internal static partial nuint BytesPerRow(nint surface);
    [LibraryImport(_library, EntryPoint = "IOSurfaceGetAllocSize")]
    internal static partial nuint AllocationSize(nint surface);
}
