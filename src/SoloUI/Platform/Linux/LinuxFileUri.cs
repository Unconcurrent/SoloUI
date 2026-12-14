using System.Text;

namespace SoloUI.Platform.Linux;

// File identifiers use URI syntax, not System.Uri's Windows-file/IRI heuristics.
// Decode Unix paths without normalizing dot segments or literal percent names.
internal static class LinuxFileUri
{
    private static readonly UTF8Encoding _utf8 = new(false, true);

    internal static bool TryGetPath(string text, out string path)
    {
        path = string.Empty;
        if (!text.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var encoded = text.AsSpan(5);
        if (encoded.StartsWith("//", StringComparison.Ordinal))
        {
            encoded = encoded[2..];
            int slash = encoded.IndexOf('/');
            if (slash < 0)
            {
                return false;
            }

            var host = encoded[..slash];
            if (!host.IsEmpty && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            encoded = encoded[slash..];
        }

        if (encoded.IsEmpty || encoded[0] != '/' || !IsPathReference(encoded))
        {
            return false;
        }

        var bytes = new byte[_utf8.GetByteCount(encoded)];
        int written = 0;
        int start = 0;
        for (int index = 0; index < encoded.Length; index++)
        {
            if (encoded[index] != '%')
            {
                continue;
            }

            written += _utf8.GetBytes(encoded[start..index], bytes.AsSpan(written));
            bytes[written++] = (byte)((Hex(encoded[index + 1]) << 4) | Hex(encoded[index + 2]));
            index += 2;
            start = index + 1;
        }

        written += _utf8.GetBytes(encoded[start..], bytes.AsSpan(written));
        try
        {
            string decoded = _utf8.GetString(bytes, 0, written);
            if (decoded.Contains('\0', StringComparison.Ordinal))
            {
                return false;
            }

            path = decoded;
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static bool IsPathReference(ReadOnlySpan<char> path)
    {
        for (int index = 0; index < path.Length; index++)
        {
            char value = path[index];
            if (value == '%')
            {
                if (index + 2 >= path.Length || Hex(path[index + 1]) < 0 || Hex(path[index + 2]) < 0)
                {
                    return false;
                }

                index += 2;
            }
            else if (char.IsSurrogate(value))
            {
                if (!char.IsHighSurrogate(value) || index + 1 >= path.Length || !char.IsLowSurrogate(path[index + 1]))
                {
                    return false;
                }

                index++;
            }
            else if (char.IsControl(value) || char.IsWhiteSpace(value) || !IsPathCharacter(value))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsPathCharacter(char value) => value >= 128 || char.IsAsciiLetterOrDigit(value)
        || "!$&'()*+,;=:@-._~/".Contains(value, StringComparison.Ordinal);

    private static int Hex(char value) => value switch
    {
        >= '0' and <= '9' => value - '0',
        >= 'a' and <= 'f' => value - 'a' + 10,
        >= 'A' and <= 'F' => value - 'A' + 10,
        _ => -1,
    };
}
