using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using SoloUI.Controls.Terminal;

namespace SoloUI.Terminal.Platform.Unix;

internal static partial class LinuxDiagnosticEditor
{
    internal static bool TryOpen(TerminalFileTarget target)
    {
        if (target.Line is not { } line) { return false; }
        string path = target.Uri.LocalPath;
        try
        {
            if (FindEditor(path) is not { } editor) { return false; }
            var start = new ProcessStartInfo(editor.Executable);
            if (editor.Blocking) { start.ArgumentList.Add("-b"); }
            start.ArgumentList.Add("--line");
            start.ArgumentList.Add(line.ToString(CultureInfo.InvariantCulture));
            if (target.Column is { } column)
            {
                start.ArgumentList.Add("--column");
                start.ArgumentList.Add(column.ToString(CultureInfo.InvariantCulture));
            }
            start.ArgumentList.Add("--");
            start.ArgumentList.Add(path);
            using var process = Process.Start(start);
            return process is not null;
        }
        catch (Exception failure) when (failure is Win32Exception or DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    private static Editor? FindEditor(string path)
    {
        nint file = FileForPath(path);
        if (file == 0) { return null; }
        nint application = 0;
        try
        {
            application = DefaultFileHandler(file, 0, 0);
            if (application == 0) { return null; }
            string? name = Marshal.PtrToStringUTF8(AppId(application)) switch
            {
                "org.kde.kwrite.desktop" => "kwrite",
                "org.kde.kate.desktop" => "kate",
                _ => null,
            };
            if (name is null) { return null; }
            string? command = Marshal.PtrToStringUTF8(AppCommand(application));
            string? executable = Marshal.PtrToStringUTF8(AppExecutable(application));
            if (executable is null || (executable != name && (!Path.IsPathFullyQualified(executable) ||
                !string.Equals(Path.GetFileName(executable), name, StringComparison.Ordinal)))) { return null; }
            // A custom wrapper or launch options are part of the desktop association. Let the normal opener honor them.
            if (command is null || !command.StartsWith(executable, StringComparison.Ordinal)) { return null; }
            var arguments = command.AsSpan(executable.Length);
            if (arguments is " %U" or " %F" or " %u" or " %f") { return new(executable, Blocking: false); }
            return name == "kate" && arguments is " -b %U" ? new(executable, Blocking: true) : null;
        }
        finally
        {
            if (application != 0) { Unref(application); }
            Unref(file);
        }
    }

    private readonly record struct Editor(string Executable, bool Blocking);

    [LibraryImport("libgio-2.0.so.0", EntryPoint = "g_file_new_for_path", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint FileForPath(string path);

    [LibraryImport("libgio-2.0.so.0", EntryPoint = "g_file_query_default_handler")]
    private static partial nint DefaultFileHandler(nint file, nint cancellation, nint error);

    [LibraryImport("libgio-2.0.so.0", EntryPoint = "g_app_info_get_id")]
    private static partial nint AppId(nint application);

    [LibraryImport("libgio-2.0.so.0", EntryPoint = "g_app_info_get_commandline")]
    private static partial nint AppCommand(nint application);

    [LibraryImport("libgio-2.0.so.0", EntryPoint = "g_app_info_get_executable")]
    private static partial nint AppExecutable(nint application);

    [LibraryImport("libgobject-2.0.so.0", EntryPoint = "g_object_unref")]
    private static partial void Unref(nint value);
}
