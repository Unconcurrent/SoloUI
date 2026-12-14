using System.Text;
using SoloUI.Input;

namespace SoloUI.Platform.Linux;

internal readonly record struct LinuxDataPayload(byte[] Bytes, bool Files)
{
    internal static LinuxDataPayload Clipboard(string text) => new(Encoding.UTF8.GetBytes(text), false);

    internal static LinuxDataPayload Drag(DragData data) => data.Files is { } files
        ? new(EncodeFileUris(files), true) : Clipboard(data.Text ?? string.Empty);

    internal static byte[] EncodeFileUris(IReadOnlyList<string> files)
    {
        var uris = new string[files.Count];
        for (int index = 0; index < uris.Length; index++)
        {
            if (files[index].Contains('\0', StringComparison.Ordinal))
            {
                throw new ArgumentException("Dragged paths cannot contain NUL.", nameof(files));
            }

            // Escape each path segment so a literal "%20" filename does not
            // turn into a space when it crosses the URI-list wire format.
            var segments = files[index].Split('/');
            for (int segment = 0; segment < segments.Length; segment++)
            {
                segments[segment] = Uri.EscapeDataString(segments[segment]);
            }

            uris[index] = "file://" + string.Join('/', segments);
        }

        return Encoding.UTF8.GetBytes(string.Join("\r\n", uris) + "\r\n");
    }

    internal bool Supports(string? mime) => Files ? mime == "text/uri-list"
        : mime is "text/plain;charset=utf-8" or "text/plain" or "UTF8_STRING";

    internal static Result<DragData, PlatformException> Decode(string text, bool files)
    {
        if (!files)
        {
            return new(new DragData(text));
        }

        var paths = DecodeFileUris(text);
        return paths.IsSuccess ? new(new DragData(paths.Value)) : new(paths.Error);
    }

    internal static Result<IReadOnlyList<string>, PlatformException> DecodeFileUris(string text)
    {
        var paths = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (!LinuxFileUri.TryGetPath(line, out string path))
            {
                return new(new PlatformException("The drag did not contain absolute local file URIs."));
            }

            paths.Add(path);
        }

        return paths.Count == 0 ? new(new PlatformException("The file drag contained no files.")) : new(paths);
    }
}
