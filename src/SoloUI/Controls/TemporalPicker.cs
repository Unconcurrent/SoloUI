using System.Drawing;
using System.Globalization;
using SoloUI.Input;

namespace SoloUI.Controls;

/// <summary>Edits nullable DateOnly, TimeOnly, DateTime, DateTimeOffset or TimeSpan values.
/// Type an ISO date or time, or open the picker with Alt+Down. Text retains incomplete drafts.</summary>
public sealed class TemporalPicker<T> : TextBox where T : struct, IFormattable
{
    private readonly FieldIcon _pick;

    /// <summary>Gets the field declarations and factory for this date or time type.</summary>
    public static new DesignTable<TemporalPicker<T>> DesignInfo { get; } =
        DesignTable.Extend<TemporalPicker<T>>(TextBox.DesignInfo, static () => new TemporalPicker<T>())
            .CodeOnly(nameof(Value), "Text owns the full draft, including incomplete dates and times.")
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Creates an empty field for the specified temporal type.</summary>
    public TemporalPicker()
    {
        var (icon, hint) = default(T) switch
        {
            DateOnly => ("calendar", "yyyy-MM-dd"),
            TimeOnly => ("clock", "HH:mm:ss.fffffff"),
            DateTime => ("calendar", "yyyy-MM-ddTHH:mm:ss"),
            DateTimeOffset => ("calendar", "yyyy-MM-ddTHH:mm:ss+00:00"),
            TimeSpan => ("timer", "[-]d.hh:mm:ss.fffffff"),
            _ => throw new NotSupportedException($"Unsupported time type {typeof(T).Name}.")
        };
        Placeholder = hint;
        Entry.TabularDigits = true;
        _pick = new FieldIcon(icon, (_, _) => Pick()) { ToolTipText = Strings.ChooseTemporalValue + "  Alt+↓" };
        AddPart(_pick, above: true);
    }

    /// <summary>Gets the current draft as a typed value, or null when empty. Assigning preserves all seven fractional digits.</summary>
    /// <exception cref="FormatException">The current draft is invalid.</exception>
    public T? Value
    {
        get => string.IsNullOrWhiteSpace(Text) ? null : TemporalText.Parse<T>(Text);
        set => Text = value?.ToString(typeof(T) == typeof(TimeSpan) ? "c" : "O", CultureInfo.InvariantCulture) ?? "";
    }

    internal override float TrailingInset => EffectiveTheme.Metrics.SmallIconSize + EffectiveTheme.Metrics.IconGap;

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size)
    {
        base.ArrangeCore(size);
        float side = EffectiveTheme.Metrics.SmallIconSize;
        _pick.ArrangeExact(new(Math.Max(0, size.Width - Padding.Right - side), (FieldBounds.Height - side) / 2, side, side));
    }

    /// <inheritdoc/>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        if (!ReadOnly && e.Key == Key.Down && e.Modifiers == KeyModifiers.Alt)
        {
            e.Handled = true;
            return Pick();
        }
        return base.OnKeyDown(e);
    }

    private async ValueTask Pick()
    {
        if (ReadOnly || Window is not { } owner || Surface?.Host is not { } host) return;
        var revision = Document.Revision;
        T? value;
        try { value = Value; }
        catch (Exception error) when (error is FormatException or OverflowException) { value = null; }
        using var dialog = new TemporalDialog(typeof(T), value);
        var answer = await dialog.ShowDialogAsync(owner);
        if (!answer.IsSuccess)
        {
            await host.Application.ReportBuiltInFailureAsync(this, answer.Error);
            return;
        }
        if (Window == owner && !ReadOnly && revision == Document.Revision &&
            answer.Value == DialogResult.OK && dialog.Selection is T result)
        {
            Value = result;
            Focus();
        }
    }
}

/// <summary>Invariant text conversion for typed time fields.</summary>
public static class TemporalText
{
    /// <summary>Parses an ISO date, time, timestamp or signed duration without discarding fractional ticks.</summary>
    public static T Parse<T>(string text) where T : struct, IFormattable
    {
        var culture = CultureInfo.InvariantCulture;
        object result = default(T) switch
        {
            DateOnly => DateOnly.ParseExact(text, "yyyy-MM-dd", culture),
            TimeOnly => TimeOnly.ParseExact(text, ["HH:mm", "HH:mm:ss", "HH:mm:ss.FFFFFFF"], culture),
            DateTime => DateTime.ParseExact(text, _timestamps, culture, DateTimeStyles.RoundtripKind),
            DateTimeOffset => DateTimeOffset.ParseExact(text, _timestamps, culture, DateTimeStyles.AssumeUniversal),
            TimeSpan => TimeSpan.ParseExact(text, "c", culture),
            _ => throw new NotSupportedException($"Unsupported time type {typeof(T).Name}.")
        };
        return (T)result;
    }

    private static readonly string[] _timestamps =
    [
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mmK",
        "yyyy-MM-dd HH:mm:ss.FFFFFFFK", "yyyy-MM-dd HH:mm:ssK", "yyyy-MM-dd HH:mmK"
    ];
}
