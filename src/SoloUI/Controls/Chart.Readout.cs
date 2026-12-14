using System.Globalization;
using SoloUI.Text;

namespace SoloUI.Controls;

public abstract partial class ChartControl
{
    private sealed partial class Presentation
    {
        private char[] _readoutCharacters = [];
        private int _readoutLength;
        private TextLayoutBuffer? _readoutLayout;

        internal void ClearReadout()
        {
            _readoutLength = 0;
            _readoutLayout = null;
        }

        internal void PrepareReadout(ChartMark? hover)
        {
            _readoutLength = 0;
            if (hover is not { } mark || _readoutBounds.Width <= 0 || _readoutBounds.Height <= 0)
            {
                return;
            }
            var culture = _chart._options.Culture ?? CultureInfo.CurrentCulture;
            if (_chart._plot.Domain is { } domain)
            {
                var series = _chart._plot.Data[mark.Series];
                var sample = series.Samples[mark.Order];
                AppendReadout(series.Series.Label);
                AppendReadout(" · ");
                if (sample.Point.Label is { } label) { AppendReadout(label); }
                else { AppendReadoutPosition(domain, sample.Position, culture); }
            }
            else { AppendReadout(_chart._plot.Slices[mark.Series].Label); }
            AppendReadout("  ");
            AppendReadout(mark.Value, _chart._options.ValueAxis.Format ?? "G", culture);
        }

        private void AppendReadoutPosition(ChartDomain domain, ChartPosition position, CultureInfo culture)
        {
            switch (domain.Kind)
            {
                case ChartDomainKind.Calendar:
                    var timeZone = _chart._options.DisplayTimeZone;
                    var instant = TimeZoneInfo.ConvertTime(new DateTimeOffset(position.Ticks, TimeSpan.Zero), timeZone);
                    AppendReadout(instant, _chart._options.DomainAxis.Format ?? "g", culture);
                    break;
                case ChartDomainKind.Category:
                    AppendReadout(domain.Categories[(int)position.Number].Label);
                    break;
                default:
                    AppendReadout(position.Number, _chart._options.DomainAxis.Format ?? "G4", culture);
                    break;
            }
        }

        private void AppendReadout(ReadOnlySpan<char> text)
        {
            int length = checked(_readoutLength + text.Length);
            if (length > _readoutCharacters.Length) { GrowReadout(length); }
            text.CopyTo(_readoutCharacters.AsSpan(_readoutLength));
            _readoutLength = length;
        }

        private void AppendReadout<T>(T value, string format, CultureInfo culture) where T : struct, ISpanFormattable
        {
            int written;
            while (!value.TryFormat(_readoutCharacters.AsSpan(_readoutLength), out written, format, culture))
            {
                GrowReadout(checked(_readoutCharacters.Length + 1));
            }
            _readoutLength += written;
        }

        private void GrowReadout(int length)
        {
            int capacity = (int)Math.Min(Array.MaxLength, Math.Max(128L, 2L * _readoutCharacters.Length));
            Array.Resize(ref _readoutCharacters, Math.Max(length, capacity));
        }
    }
}
