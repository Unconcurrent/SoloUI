using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace SoloUI.Terminal.Platform.Windows;

internal static partial class WindowsElevationPipe
{
    internal static NamedPipeServerStream Listen(string name, PipeDirection direction)
    {
        if (!OperatingSystem.IsWindows()) { throw new PlatformNotSupportedException(); }
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new UnauthorizedAccessException("The Windows user is unavailable.");
        if (ConvertDescriptor($"D:P(A;;GA;;;{user.Value})", 1, out nint descriptor, 0) == 0)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        try
        {
            var security = new SecurityAttributes { Size = Marshal.SizeOf<SecurityAttributes>(), Descriptor = descriptor };
            const uint overlappedFirstInstance = 0x40080000;
            const uint rejectRemoteClients = 8;
            var pipe = CreateNamedPipe($@"\\.\pipe\{name}", overlappedFirstInstance | (uint)direction, rejectRemoteClients,
                1, 0, 0, 0, in security);
            if (pipe.IsInvalid)
            {
                int error = Marshal.GetLastPInvokeError();
                pipe.Dispose();
                throw new Win32Exception(error);
            }

            return new NamedPipeServerStream(direction, isAsync: true, isConnected: false, pipe);
        }
        finally { _ = LocalFree(descriptor); }
    }

    internal static async Task AcceptAsync(NamedPipeServerStream pipe, uint process, uint session, CancellationToken cancellation)
    {
        while (true)
        {
            await pipe.WaitForConnectionAsync(cancellation).ConfigureAwait(false);
            if (GetNamedPipeClientProcessId(pipe.SafePipeHandle, out uint peer) != 0 && peer == process &&
                GetNamedPipeClientSessionId(pipe.SafePipeHandle, out uint peerSession) != 0 && peerSession == session)
            {
                return;
            }

            pipe.Disconnect();
        }
    }

    internal static async Task<NamedPipeClientStream> ConnectAsync(string name, PipeDirection direction, uint owner, uint session,
        CancellationToken cancellation)
    {
        var pipe = new NamedPipeClientStream(".", name, direction, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
        try
        {
            await pipe.ConnectAsync(5000, cancellation).ConfigureAwait(false);
            if (GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint peer) == 0 || peer != owner ||
                GetNamedPipeServerSessionId(pipe.SafePipeHandle, out uint peerSession) == 0 || peerSession != session)
            {
                throw new UnauthorizedAccessException("The Windows elevation connection belongs to a different process.");
            }

            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal static bool IsElevated()
    {
        if (!OperatingSystem.IsWindows()) { return false; }
        using var identity = WindowsIdentity.GetCurrent();
        return GetTokenInformation(identity.AccessToken, 20, out int elevated, sizeof(int), out _) != 0 && elevated != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        internal int Size;
        internal nint Descriptor;
        internal int Inherit;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW",
        StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial int ConvertDescriptor(string description, uint version, out nint descriptor, nint size);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateNamedPipeW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafePipeHandle CreateNamedPipe(string name, uint access, uint mode, uint instances,
        uint output, uint input, uint timeout, in SecurityAttributes attributes);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);

    [LibraryImport("kernel32.dll")]
    private static partial int GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint process);

    [LibraryImport("kernel32.dll")]
    private static partial int GetNamedPipeClientSessionId(SafePipeHandle pipe, out uint session);

    [LibraryImport("kernel32.dll")]
    private static partial int GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint process);

    [LibraryImport("kernel32.dll")]
    private static partial int GetNamedPipeServerSessionId(SafePipeHandle pipe, out uint session);

    [LibraryImport("advapi32.dll")]
    private static partial int GetTokenInformation(SafeAccessTokenHandle token, int kind, out int value, int size, out int copied);
}
