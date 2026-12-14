using System.Globalization;

namespace QuickJS.Aot.Binding;

/// <summary>Enum names and values supplied by generated code, without runtime enum discovery.</summary>
public sealed class EnumCodec(string[] names, ulong[] values, bool flags, int width, bool signed)
{
    private readonly ulong _mask = ulong.MaxValue >> (64 - width);

    public ulong Parse(string text)
    {
        var source = text.AsSpan().Trim();
        if (source.IsEmpty) throw new ArgumentException("An enum value is required.", nameof(text));
        if (char.IsAsciiDigit(source[0]) || source[0] is '+' or '-')
        {
            try
            {
                if (signed)
                {
                    long number = long.Parse(source, NumberStyles.Integer, CultureInfo.InvariantCulture);
                    long maximum = width == 64 ? long.MaxValue : (1L << (width - 1)) - 1;
                    if (number < -maximum - 1 || number > maximum) throw new OverflowException();
                    return unchecked((ulong)number) & _mask;
                }
                ulong unsigned = ulong.Parse(source, NumberStyles.Integer, CultureInfo.InvariantCulture);
                if (unsigned > _mask) throw new OverflowException();
                return unsigned;
            }
            catch (FormatException) { /* Match a declared name before rejecting the text. */ }
        }
        ulong result = 0;
        while (true)
        {
            int comma = source.IndexOf(',');
            var name = (comma < 0 ? source : source[..comma]).Trim();
            bool found = false;
            for (int i = 0; i < names.Length; i++)
                if (name.Equals(names[i], StringComparison.OrdinalIgnoreCase))
                { result |= values[i]; found = true; break; }
            if (!found) throw new ArgumentException("Requested enum value was not found.", nameof(text));
            if (comma < 0) return result;
            source = source[(comma + 1)..];
        }
    }

    public string Format(ulong value)
    {
        value &= _mask;
        for (int i = 0; i < values.Length; i++)
            if (values[i] == value) return names[i];
        if (flags && value != 0)
        {
            ulong remaining = value;
            // An enum has at most 64 independently selected bits, even when it declares
            // many aliases/composite values. Every selected value removes at least one.
            Span<int> selected = stackalloc int[64];
            int count = 0;
            for (int i = values.Length - 1; i >= 0; i--)
                if (values[i] != 0 && (remaining & values[i]) == values[i])
                { selected[count++] = i; remaining &= ~values[i]; }
            if (remaining == 0)
            {
                var parts = new string[count];
                for (int i = 0; i < count; i++) parts[i] = names[selected[count - i - 1]];
                return string.Join(", ", parts);
            }
        }
        if (signed)
        {
            long number = unchecked((long)(value << (64 - width))) >> (64 - width);
            return number.ToString(CultureInfo.InvariantCulture);
        }
        return value.ToString(CultureInfo.InvariantCulture);
    }
}
