using System.Runtime.InteropServices;
using QuickJS.Aot.Native;

namespace QuickJS.Aot;

/// <summary>
/// Opaque, allocation-free view of a QuickJS value. It is meaningful only to the engine that produced
/// it and is deliberately unsafe to retain without an explicit <see cref="JsRoot"/>. Managed code does
/// not interpret its architecture-dependent contents; the native shim normalizes them to 16 bytes.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct JsValue
{
    internal readonly ulong A;
    internal readonly ulong B;

    internal JsValue(QjsValue raw)
    {
        A = raw.A;
        B = raw.B;
    }

    internal QjsValue Raw => new() { A = A, B = B };
}

internal static class Utf8
{
    public static byte[] Z(string value)
    {
        var count = System.Text.Encoding.UTF8.GetByteCount(value);
        var bytes = new byte[count + 1];
        System.Text.Encoding.UTF8.GetBytes(value, bytes);
        return bytes;
    }
}
