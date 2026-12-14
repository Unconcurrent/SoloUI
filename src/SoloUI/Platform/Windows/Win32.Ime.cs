using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal static unsafe partial class Win32
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct CandidateForm
    {
        internal uint Index;
        internal uint Style;
        internal Point Position;
        internal Rect Exclude;
    }

    [LibraryImport("imm32.dll")]
    internal static partial nint ImmGetContext(nint window);

    [LibraryImport("imm32.dll")]
    internal static partial int ImmReleaseContext(nint window, nint context);

    [LibraryImport("imm32.dll")]
    internal static partial int ImmAssociateContextEx(nint window, nint context, uint flags);

    [LibraryImport("imm32.dll")]
    internal static partial int ImmNotifyIME(nint context, uint action, uint index, uint value);

    [LibraryImport("imm32.dll")]
    internal static partial int ImmSetCandidateWindow(nint context, in CandidateForm candidate);

    [LibraryImport("imm32.dll", EntryPoint = "ImmGetCompositionStringW")]
    internal static partial int ImmGetCompositionString(nint context, uint index, char* buffer, uint bytes);
}
