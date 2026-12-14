using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SoloUI.Terminal.Platform.Windows;

internal static partial class WindowsPseudoConsole
{
    private static readonly Lazy<AppLocal?> _appLocal = new(LoadAppLocal);
    private static readonly Lazy<bool> _wine = new(DetectWine);

    internal static bool UsesWineConsole => _wine.Value;
    internal static bool UsesAppLocalConsole => _appLocal.Value is not null;

    internal static int Create(Coord size, SafeFileHandle input, SafeFileHandle output, out nint console,
        out int keyboardFlagCeiling)
    {
        keyboardFlagCeiling = 0;
        if (_appLocal.Value is not { } provider) { return CreatePseudoConsole(size, input, output, 0, out console); }

        int result = provider.Create(size, input, output, out console);
        if (result >= 0) { keyboardFlagCeiling = 1; } // Kitty disambiguation on the app-local console.
        return result;
    }

    internal static int Pack(nint server, nint reference, nint signal, out nint console)
    {
        if (_appLocal.Value is not { } provider)
        {
            throw new PlatformNotSupportedException("A delegated console requires the app-local Windows console provider.");
        }

        return provider.Pack(server, reference, signal, out console);
    }

    internal static int Release(nint console) => _appLocal.Value?.Release(console) ?? 0;

    internal static int Resize(nint console, Coord size) =>
        _appLocal.Value?.Resize(console, size) ?? ResizePseudoConsole(console, size);

    internal static void Close(nint console)
    {
        if (_appLocal.Value is { } provider) { provider.Close(console); }
        else { ClosePseudoConsole(console); }
    }

    private static bool DetectWine()
    {
        nint module = GetModuleHandle("ntdll.dll");
        return module != 0 && NativeLibrary.TryGetExport(module, "wine_get_version", out _);
    }

    private static AppLocal? LoadAppLocal()
    {
        // Wine hosts its own console service. The Microsoft app-local host cannot attach to it.
        if (UsesWineConsole) { return null; }

        var process = RuntimeInformation.ProcessArchitecture;
        var host = RuntimeInformation.OSArchitecture;
        bool supported = process switch
        {
            Architecture.X86 => host is Architecture.X86 or Architecture.X64 or Architecture.Arm64,
            Architecture.X64 => host is Architecture.X64 or Architecture.Arm64,
            Architecture.Arm64 => host == Architecture.Arm64,
            _ => false,
        };
        if (!supported) { return null; }

        string folder = Path.Combine(AppContext.BaseDirectory, "conpty", process.ToString().ToLowerInvariant());
        string library = Path.Combine(folder, "conpty.dll");
        string executable = Path.Combine(folder, host.ToString().ToLowerInvariant(), "OpenConsole.exe");
        if (!File.Exists(library) || !File.Exists(executable)) { return null; }

        nint module = 0;
        try
        {
            module = NativeLibrary.Load(library);
            return new AppLocal(module);
        }
        catch (Exception failure) when (failure is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            if (module != 0) { NativeLibrary.Free(module); }
            throw new IOException($"Could not load the app-local Windows console provider at '{library}'.", failure);
        }
    }

    private sealed unsafe class AppLocal(nint module)
    {
        private readonly delegate* unmanaged[Stdcall]<Coord, nint, nint, uint, nint*, int> _create =
            (delegate* unmanaged[Stdcall]<Coord, nint, nint, uint, nint*, int>)NativeLibrary.GetExport(module, "ConptyCreatePseudoConsole");
        private readonly delegate* unmanaged[Stdcall]<nint, int> _release =
            (delegate* unmanaged[Stdcall]<nint, int>)NativeLibrary.GetExport(module, "ConptyReleasePseudoConsole");
        private readonly delegate* unmanaged[Stdcall]<nint, Coord, int> _resize =
            (delegate* unmanaged[Stdcall]<nint, Coord, int>)NativeLibrary.GetExport(module, "ConptyResizePseudoConsole");
        private readonly delegate* unmanaged[Stdcall]<nint, void> _close =
            (delegate* unmanaged[Stdcall]<nint, void>)NativeLibrary.GetExport(module, "ConptyClosePseudoConsole");

        internal int Create(Coord size, SafeFileHandle input, SafeFileHandle output, out nint console)
        {
            nint handle = 0;
            int result = _create(size, input.DangerousGetHandle(), output.DangerousGetHandle(), 0, &handle);
            GC.KeepAlive(input);
            GC.KeepAlive(output);
            console = handle;
            return result;
        }

        internal int Pack(nint server, nint reference, nint signal, out nint console)
        {
            var pack = (delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)
                NativeLibrary.GetExport(module, "ConptyPackPseudoConsole");
            nint handle = 0;
            int result = pack(server, reference, signal, &handle);
            console = handle;
            return result;
        }

        internal int Release(nint console) => _release(console);

        internal int Resize(nint console, Coord size) => _resize(console, size);

        internal void Close(nint console) => _close(console);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Coord(short Column, short Row);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandle(string name);

    [LibraryImport("kernel32.dll")]
    private static partial int CreatePseudoConsole(Coord size, SafeFileHandle input, SafeFileHandle output, uint flags, out nint console);

    [LibraryImport("kernel32.dll")]
    private static partial int ResizePseudoConsole(nint console, Coord size);

    [LibraryImport("kernel32.dll")]
    private static partial void ClosePseudoConsole(nint console);
}
