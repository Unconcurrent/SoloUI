using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal static class PortalFileChooser
{
    internal static Result<DbusMessage, PlatformException> Create(string parent, string token, FileDialogOptions options, bool save)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Filters);
        if (options.InitialDirectory is { } directory && !System.IO.Path.IsPathFullyQualified(directory))
        {
            throw new ArgumentException("The initial directory must be absolute.", nameof(options));
        }

        if (options.InitialDirectory?.Contains('\0', StringComparison.Ordinal) == true)
        {
            throw new ArgumentException("A directory cannot contain NUL.", nameof(options));
        }

        var created = DbusMessage.CreateCall("org.freedesktop.portal.Desktop\0"u8, "/org/freedesktop/portal/desktop\0"u8,
            "org.freedesktop.portal.FileChooser\0"u8, save ? "SaveFile\0"u8 : "OpenFile\0"u8);
        if (!created.IsSuccess)
        {
            return created;
        }

        var message = created.Value;
        bool transferred = false;
        try
        {
            var writer = message.Append();
            if (!writer.String(parent) || !writer.String(options.Title ?? string.Empty)
                || !writer.Open('a', "{sv}\0"u8, out var dictionary))
            {
                return Failure();
            }

            try
            {
                bool written = PortalOptions.String(ref dictionary, "handle_token", token)
                    && PortalOptions.Boolean(ref dictionary, "modal", true)
                    && (save || PortalOptions.Boolean(ref dictionary, "multiple", options.AllowMultiple))
                    && (options.InitialDirectory is null
                        || PortalOptions.Path(ref dictionary, "current_folder", options.InitialDirectory))
                    && (!save || options.SuggestedName is null
                        || PortalOptions.String(ref dictionary, "current_name", options.SuggestedName))
                    && (options.Filters.Count == 0 || PortalOptions.Filters(ref dictionary, options.Filters));
                if (!written || !writer.Close(ref dictionary))
                {
                    return Failure();
                }

                transferred = true;
                return new(message);
            }
            finally
            {
                if (dictionary.IsOpen)
                {
                    writer.Abandon(ref dictionary);
                }
            }
        }
        finally
        {
            if (!transferred)
            {
                message.Dispose();
            }
        }
    }

    internal static Result<IReadOnlyList<string>, Exception> ReadFiles(DbusMessage response)
    {
        var reader = response.Read();
        if (!reader.TryUInt32(out uint code) || code != 0 || reader.Type != 'a' || !reader.TryContainer(out var results))
        {
            return BadResponse();
        }

        while (results.Type != 0)
        {
            if (results.Type != 'e' || !results.TryContainer(out var entry) || !entry.TryString(out string key)
                || entry.Type != 'v' || !entry.TryContainer(out var variant))
            {
                return BadResponse();
            }

            if (!string.Equals(key, "uris", StringComparison.Ordinal))
            {
                continue;
            }

            if (variant.Type != 'a' || !variant.TryContainer(out var uris))
            {
                return BadResponse();
            }

            var paths = new List<string>();
            while (uris.Type != 0)
            {
                if (uris.Type != 's' || !uris.TryString(out string text) || !LinuxFileUri.TryGetPath(text, out string path))
                {
                    return BadResponse();
                }

                paths.Add(path);
            }

            return paths.Count > 0 ? new(paths.AsReadOnly()) : BadResponse();
        }

        return BadResponse();
    }

    private static Result<DbusMessage, PlatformException> Failure() =>
        new(new PlatformException("The portal file chooser options could not be written."));

    private static Result<IReadOnlyList<string>, Exception> BadResponse() =>
        new(new PlatformException("The portal did not return a nonempty list of absolute local file paths."));
}
