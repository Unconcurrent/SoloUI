using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class DbusEventLoop
{
    [ThreadStatic]
    private static ExceptionDispatchInfo? _unassociatedFailure;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int AddNative(nint source, nint data)
    {
        DbusEventLoop? owner = null;
        try
        {
            Registration context = Context(data);
            owner = context.Owner;
            owner.Add(source, context.Timeout);
            return 1;
        }
        catch (Exception error)
        {
            Preserve(owner, error);
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void RemoveNative(nint source, nint data)
    {
        DbusEventLoop? owner = null;
        try
        {
            Registration context = Context(data);
            owner = context.Owner;
            owner.Remove(source, context.Timeout);
        }
        catch (Exception error)
        {
            Preserve(owner, error);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ToggleNative(nint source, nint data)
    {
        DbusEventLoop? owner = null;
        try
        {
            Registration context = Context(data);
            owner = context.Owner;
            owner.Toggle(source, context.Timeout);
        }
        catch (Exception error)
        {
            Preserve(owner, error);
        }
    }

    private static Registration Context(nint data) => GCHandle.FromIntPtr(data).Target as Registration
        ?? throw new InvalidOperationException("A native D-Bus callback has no live registration context.");

    private static void Preserve(DbusEventLoop? owner, Exception error)
    {
        if (owner is null)
        {
            _unassociatedFailure ??= ExceptionDispatchInfo.Capture(error);
        }
        else
        {
            owner._callbackFailure ??= ExceptionDispatchInfo.Capture(error);
        }
    }
}
