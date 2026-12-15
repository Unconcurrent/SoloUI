using static System.Globalization.CultureInfo;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace SoloUI.Terminal.Platform;

internal static partial class MachineInfo
{
    internal static void Append(StringBuilder result)
    {
        if (OperatingSystem.IsWindows())
        {
            var name = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
                "ProcessorNameString", null);
            result.AppendLine(InvariantCulture, $"cpu={name}");
            var memory = new MemoryStatus { Length = 64 };
            if (GlobalMemoryStatusEx(ref memory) != 0)
            {
                result.AppendLine(InvariantCulture, $"physicalBytes={memory.Total} availableBytes={memory.Available}");
            }
        }
        else if (OperatingSystem.IsMacOS()) { Mac(result); }
        else if (OperatingSystem.IsLinux())
        {
            foreach (var line in File.ReadLines("/proc/cpuinfo"))
            {
                if (!line.StartsWith("model name", StringComparison.Ordinal)) { continue; }
                result.AppendLine(InvariantCulture, $"cpu={line.Split(':')[1].Trim()}");
                break;
            }
            foreach (var line in File.ReadLines("/proc/meminfo"))
            {
                if (line.StartsWith("MemTotal:", StringComparison.Ordinal) || line.StartsWith("MemAvailable:", StringComparison.Ordinal))
                {
                    result.AppendLine(line);
                }
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct MemoryStatus
    {
        internal uint Length;
        internal uint Load;
        internal ulong Total;
        internal ulong Available;
    }

    [LibraryImport("kernel32.dll")]
    private static partial int GlobalMemoryStatusEx(ref MemoryStatus status);

    private static unsafe void Mac(StringBuilder result)
    {
        byte* cpu = stackalloc byte[256];
        nuint length = 256;
        if (Sysctl("machdep.cpu.brand_string", cpu, ref length, null, 0) == 0)
        {
            result.AppendLine(InvariantCulture, $"cpu={Marshal.PtrToStringUTF8((nint)cpu)}");
        }
        ulong total = 0;
        length = sizeof(ulong);
        if (Sysctl("hw.memsize", &total, ref length, null, 0) == 0) { result.AppendLine(InvariantCulture, $"physicalBytes={total}"); }
        uint* stats = stackalloc uint[64];
        uint count = 64;
        uint host = Host();
        try
        {
            if (Statistics(host, 4, stats, ref count) == 0 && count != 0)
            {
                result.AppendLine(InvariantCulture, $"freeBytes={(long)stats[0] * Environment.SystemPageSize}");
            }
        }
        finally { _ = Deallocate(TaskSelf(), host); }
    }

    private const string _system = "/usr/lib/libSystem.B.dylib";

    [LibraryImport(_system, EntryPoint = "sysctlbyname", StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int Sysctl(string name, void* output, ref nuint length, void* input, nuint inputLength);

    [LibraryImport(_system, EntryPoint = "mach_host_self")]
    private static partial uint Host();

    [LibraryImport(_system, EntryPoint = "host_statistics64")]
    private static unsafe partial int Statistics(uint host, int flavor, uint* fields, ref uint count);

    [LibraryImport(_system, EntryPoint = "mach_task_self")]
    private static partial uint TaskSelf();

    [LibraryImport(_system, EntryPoint = "mach_port_deallocate")]
    private static partial int Deallocate(uint task, uint port);
}
