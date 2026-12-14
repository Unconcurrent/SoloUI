using System.Globalization;
using System.Net;
using System.Text;
using SoloUI.Terminal.Configuration;

namespace SoloUI.Terminal.Console;

internal static class TerminalDirectory
{
    internal readonly record struct NamingLocation(string Host, TabNameDirectory? Directory);

    private static readonly UTF8Encoding _strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    internal static string? ReadReport(ReadOnlySpan<char> value)
    {
        if (!value.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) { return null; }
        value = value[7..];
        int slash = value.IndexOf('/');
        if (slash < 0 || !IsLocalHost(value[..slash])) { return null; }

        string? path = DecodePath(value[slash..]);
        if (path is null || path.StartsWith("//", StringComparison.Ordinal)) { return null; }
        if (OperatingSystem.IsWindows())
        {
            if (!IsDrivePath(path)) { return null; }
            path = path[1..];
        }

        try { return Path.GetFullPath(path); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    internal static string? ReadPowerShellUnc(ReadOnlySpan<char> value)
    {
        const string marker = "soloterm-unc;";
        if (!OperatingSystem.IsWindows() || !value.StartsWith(marker, StringComparison.Ordinal)) { return null; }
        value = value[marker.Length..];
        if (!value.StartsWith("file://", StringComparison.Ordinal) ||
            !Uri.TryCreate(value.ToString(), UriKind.Absolute, out var uri) ||
            !uri.IsUnc || uri.Host.Length == 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        {
            return null;
        }
        string? path = DecodePath(uri.AbsolutePath);
        if (path is not { Length: > 1 } || path.StartsWith("//", StringComparison.Ordinal)) { return null; }
        try { return Path.GetFullPath(@"\\" + uri.IdnHost + path.Replace('/', '\\')); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    internal static NamingLocation? ReadRemoteReport(ReadOnlySpan<char> value)
    {
        if (!value.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) { return null; }
        value = value[7..];
        int slash = value.IndexOf('/');
        if (slash < 0 || NamingHost(value[..slash]) is not { } host || IsLocalNamingHost(host)) { return null; }
        string? path = DecodePath(value[slash..]);
        return path is not null && !path.StartsWith("//", StringComparison.Ordinal)
            ? new(host, TabNameDirectory.Remote(host, path)) : null;
    }

    internal static NamingLocation? ReadNamingTitle(ReadOnlySpan<char> title)
    {
        int at = title.IndexOf('@');
        if (at <= 0 || at == title.Length - 1) { return null; }
        var user = title[..at];
        foreach (char letter in user)
        {
            if (char.IsWhiteSpace(letter) || char.IsControl(letter) || letter is ':' or '/') { return null; }
        }

        var location = title[(at + 1)..];
        int colon = location[0] == '[' ? location.IndexOf(']') + 1 : location.IndexOf(':');
        if (colon <= 0 || colon >= location.Length || location[colon] != ':' ||
            NamingHost(location[..colon]) is not { } host) { return null; }
        var path = location[(colon + 1)..].TrimStart();
        bool home = path.SequenceEqual("~") || path.StartsWith("~/", StringComparison.Ordinal);
        bool local = IsLocalNamingHost(host);
        bool posix = path.StartsWith("/", StringComparison.Ordinal) && !path.StartsWith("//", StringComparison.Ordinal);
        if (!home && !posix && !(local && OperatingSystem.IsWindows() && Path.IsPathFullyQualified(path)))
        {
            return null;
        }
        foreach (char letter in path)
        {
            if (char.IsControl(letter)) { return null; }
        }
        if (local)
        {
            return new(host, home ? null : TabNameDirectory.Local(path.ToString()));
        }
        return new(host, TabNameDirectory.Remote(home ? user.ToString() + "@" + host : host, path.ToString()));
    }

    private static string? NamingHost(ReadOnlySpan<char> host)
    {
        string name = host.TrimEnd('.').ToString();
        return Uri.CheckHostName(name) == UriHostNameType.Unknown ? null : name.ToLowerInvariant();
    }

    private static bool IsLocalNamingHost(string host) => IsLocalHost(host) ||
        IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);

    private static bool IsLocalHost(ReadOnlySpan<char> host) => host.IsEmpty ||
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);

    private static bool IsDrivePath(ReadOnlySpan<char> path) =>
        path is ['/', >= 'A' and <= 'Z' or >= 'a' and <= 'z', ':', '/', ..] && !path[4..].Contains(':');

    private static string? DecodePath(ReadOnlySpan<char> path)
    {
        foreach (char value in path)
        {
            if (char.IsWhiteSpace(value) || value is '?' or '#' or '\\') { return null; }
        }
        try
        {
            byte[] bytes = _strictUtf8.GetBytes(path.ToString());
            int length = DecodeEscapes(bytes);
            if (length < 0) { return null; }
            string decoded = _strictUtf8.GetString(bytes, 0, length);
            return decoded.Any(value => char.IsControl(value) || value == '\\') ? null : decoded;
        }
        catch (ArgumentException) { return null; }
    }

    private static int DecodeEscapes(Span<byte> bytes)
    {
        int write = 0;
        for (int read = 0; read < bytes.Length; read++)
        {
            byte value = bytes[read];
            if (value == '%')
            {
                if (read + 2 >= bytes.Length ||
                    !byte.TryParse(bytes.Slice(read + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value))
                {
                    return -1;
                }
                read += 2;
            }
            bytes[write++] = value;
        }
        return write;
    }
}
