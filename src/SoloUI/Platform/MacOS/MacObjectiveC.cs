using System.Runtime.InteropServices;

namespace SoloUI.Platform.MacOS;

// AppKit's Objective-C methods use fixed signatures here. arm64 variadic
// calls would place the arguments in different locations.
internal static unsafe partial class MacObjectiveC
{
    private const string _runtime = "/usr/lib/libobjc.A.dylib";
    private const string _system = "/usr/lib/libSystem.B.dylib";

    [LibraryImport(_system, EntryPoint = "pthread_main_np")]
    internal static partial int IsMainThread();

    [LibraryImport(_runtime, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint Class(string name);

    [LibraryImport(_runtime, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint Selector(string name);

    [LibraryImport(_runtime, EntryPoint = "objc_autoreleasePoolPush")]
    internal static partial nint PushPool();

    [LibraryImport(_runtime, EntryPoint = "objc_autoreleasePoolPop")]
    internal static partial void PopPool(nint pool);

    [LibraryImport(_runtime, EntryPoint = "objc_allocateClassPair", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint AllocateClass(nint parent, string name, nuint additionalBytes);

    [LibraryImport(_runtime, EntryPoint = "objc_registerClassPair")]
    internal static partial void RegisterClass(nint type);

    [LibraryImport(_runtime, EntryPoint = "objc_disposeClassPair")]
    internal static partial void DisposeClass(nint type);

    [LibraryImport(_runtime, EntryPoint = "objc_getProtocol", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint Protocol(string name);

    [LibraryImport(_runtime, EntryPoint = "class_addProtocol")]
    internal static partial byte AddProtocol(nint type, nint protocol);

    [LibraryImport(_runtime, EntryPoint = "class_addMethod", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial byte AddMethod(nint type, nint selector, nint implementation, string encoding);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial nint Get(nint receiver, nint selector);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial nint Get(nint receiver, nint selector, nint argument);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial nint Get(nint receiver, nint selector, nint first, nint second, nint third);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial nint Get(nint receiver, nint selector, nuint argument);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial nint Get(nint receiver, nint selector, double argument);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial nint Get(nint receiver, nint selector, char* characters, nuint length);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial nint Get(nint receiver, nint selector, MacRect bounds);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial nint Get(nint receiver, nint selector, MacRect rect, nuint choices, nint owner, nint userInfo);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial nint Get(nint receiver, nint selector, byte* bytes, nuint length);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial nint Get(nint receiver, nint selector, nint image, MacPoint point);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial nint Get(nint receiver, nint selector, nint image, MacSize size);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSendSuper")]
    internal static partial void SendSuper(ref MacSuper callee, nint selector);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSendSuper")]
    internal static partial byte SendSuperBoolean(ref MacSuper callee, nint selector, nint argument);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial nint InitWindow(nint receiver, nint selector, MacRect bounds, nuint style, nuint backing, byte defer);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial nint NextEvent(nint receiver, nint selector, nuint mask, nint expiry, nint mode, byte dequeue);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial nint OtherEvent(nint receiver, nint selector, nuint type, MacPoint location, nuint modifiers,
        double timestamp, nint windowNumber, nint context, short subtype, nint data1, nint data2);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial void Send(nint receiver, nint selector);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial void Send(nint receiver, nint selector, nint argument);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial void Send(nint receiver, nint selector, nint argument, byte value);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial void Send(nint receiver, nint selector, nint first, nint second);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial void Send(nint receiver, nint selector, nint first, nint second, nint third);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial void Send(nint receiver, nint selector, nint first, nint second, nint third, nint fourth);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial void Send(nint receiver, nint selector, byte argument);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial void Send(nint receiver, nint selector, MacPoint point);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial void Send(nint receiver, nint selector, MacSize size);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial void Send(nint receiver, nint selector, MacRect rect);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial void Send(nint receiver, nint selector, MacRect rect, byte display);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial void Send(nint receiver, nint selector, MacRect rect, nint contents);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial void Send(nint receiver, nint selector, double argument);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial void Send(nint receiver, nint selector, char* characters, MacRange range);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial byte Boolean(nint receiver, nint selector);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial byte Boolean(nint receiver, nint selector, nint argument);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial byte Boolean(nint receiver, nint selector, nint first, nint second);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial double Number(nint receiver, nint selector);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial MacPoint Point(nint receiver, nint selector);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial MacPoint Point(nint receiver, nint selector, nint argument);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial nint Get(nint receiver, nint selector, nuint first, nint second);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial MacPoint Point(nint receiver, nint selector, MacPoint point);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    internal static partial MacPoint Point(nint receiver, nint selector, MacPoint point, nint view);

    internal static MacRect Rect(nint receiver, nint selector)
    {
        if (receiver == 0) { return default; }
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64) { return RectRegister(receiver, selector); }
        RectMemory(out var result, receiver, selector);
        return result;
    }

    internal static MacRect Rect(nint receiver, nint selector, MacRect value)
    {
        if (receiver == 0) { return default; }
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64) { return RectRegister(receiver, selector, value); }
        RectMemory(out var result, receiver, selector, value);
        return result;
    }

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    private static partial MacRect RectRegister(nint receiver, nint selector);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend")]
    private static partial MacRect RectRegister(nint receiver, nint selector, MacRect value);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend_stret")]
    private static partial void RectMemory(out MacRect result, nint receiver, nint selector);

    [LibraryImport(_runtime, EntryPoint = "objc_msgSend_stret")]
    private static partial void RectMemory(out MacRect result, nint receiver, nint selector, MacRect value);
}

[StructLayout(LayoutKind.Sequential)]
internal record struct MacSuper(nint Receiver, nint Superclass);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct MacPoint(double X, double Y);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct MacSize(double Width, double Height);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct MacRect(MacPoint Origin, MacSize Size)
{
    internal MacRect(double x, double y, double width, double height) : this(new(x, y), new(width, height)) { }
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct MacRange(nuint Location, nuint Length);

internal readonly ref struct MacAutoreleasePool
{
    private readonly nint _pool;

    public MacAutoreleasePool() => _pool = MacObjectiveC.PushPool();

    public void Dispose() => MacObjectiveC.PopPool(_pool);
}

internal readonly unsafe ref struct MacString
{
    internal nint Handle { get; }

    internal MacString(ReadOnlySpan<char> value)
    {
        fixed (char* chars = value)
        {
            nint owned = MacObjectiveC.Get(MacObjectiveC.Class("NSString"), MacObjectiveC.Selector("alloc"));
            Handle = MacObjectiveC.Get(owned, MacObjectiveC.Selector("initWithCharacters:length:"), chars, (nuint)value.Length);
        }
    }

    public void Dispose() => MacObjectiveC.Send(Handle, MacObjectiveC.Selector("release"));
}
