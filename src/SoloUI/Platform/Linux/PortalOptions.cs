using System.Runtime.Versioning;
using System.Text;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal static class PortalOptions
{
    private delegate bool WriteValue<in TValue>(ref DbusWriter writer, TValue value);

    internal static bool String(ref DbusWriter dictionary, string key, string value) =>
        Write(ref dictionary, key, "s\0"u8, value, static (ref DbusWriter writer, string text) => writer.String(text));

    internal static bool Boolean(ref DbusWriter dictionary, string key, bool value) =>
        Write(ref dictionary, key, "b\0"u8, value, static (ref DbusWriter writer, bool flag) => writer.Boolean(flag));

    internal static bool Path(ref DbusWriter dictionary, string key, string path) =>
        Write(ref dictionary, key, "ay\0"u8, Encoding.UTF8.GetBytes(path + '\0'), WriteBytes);

    internal static bool Filters(ref DbusWriter dictionary, IReadOnlyList<FileDialogFilter> filters) =>
        Write(ref dictionary, "filters", "a(sa(us))\0"u8, filters, WriteFilters);

    private static bool Write<TValue>(ref DbusWriter dictionary, string key, ReadOnlySpan<byte> signature,
        TValue value, WriteValue<TValue> write)
    {
        if (!dictionary.Open('e', [], out var entry))
        {
            return false;
        }

        try
        {
            if (!entry.String(key) || !entry.Open('v', signature, out var variant))
            {
                return false;
            }

            try
            {
                return write(ref variant, value) && entry.Close(ref variant) && dictionary.Close(ref entry);
            }
            finally
            {
                if (variant.IsOpen)
                {
                    entry.Abandon(ref variant);
                }
            }
        }
        finally
        {
            if (entry.IsOpen)
            {
                dictionary.Abandon(ref entry);
            }
        }
    }

    private static bool WriteBytes(ref DbusWriter variant, byte[] bytes)
    {
        if (!variant.Open('a', "y\0"u8, out var array))
        {
            return false;
        }

        try
        {
            foreach (byte value in bytes)
            {
                if (!array.Byte(value))
                {
                    return false;
                }
            }

            return variant.Close(ref array);
        }
        finally
        {
            if (array.IsOpen)
            {
                variant.Abandon(ref array);
            }
        }
    }

    private static bool WriteFilters(ref DbusWriter variant, IReadOnlyList<FileDialogFilter> filters)
    {
        if (!variant.Open('a', "(sa(us))\0"u8, out var array))
        {
            return false;
        }

        try
        {
            foreach (FileDialogFilter filter in filters)
            {
                ArgumentNullException.ThrowIfNull(filter);
                if (!WriteFilter(ref array, filter))
                {
                    return false;
                }
            }

            return variant.Close(ref array);
        }
        finally
        {
            if (array.IsOpen)
            {
                variant.Abandon(ref array);
            }
        }
    }

    private static bool WriteFilter(ref DbusWriter array, FileDialogFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter.Patterns);
        if (!array.Open('r', [], out var item))
        {
            return false;
        }

        try
        {
            if (!item.String(filter.Name) || !item.Open('a', "(us)\0"u8, out var patterns))
            {
                return false;
            }

            try
            {
                foreach (string pattern in filter.Patterns)
                {
                    if (!WritePattern(ref patterns, pattern))
                    {
                        return false;
                    }
                }

                return item.Close(ref patterns) && array.Close(ref item);
            }
            finally
            {
                if (patterns.IsOpen)
                {
                    item.Abandon(ref patterns);
                }
            }
        }
        finally
        {
            if (item.IsOpen)
            {
                array.Abandon(ref item);
            }
        }
    }

    private static bool WritePattern(ref DbusWriter patterns, string pattern)
    {
        if (!patterns.Open('r', [], out var item))
        {
            return false;
        }

        try
        {
            return item.UInt32(0) && item.String(pattern) && patterns.Close(ref item);
        }
        finally
        {
            if (item.IsOpen)
            {
                patterns.Abandon(ref item);
            }
        }
    }
}
