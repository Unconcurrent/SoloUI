using System.Globalization;

namespace SoloUI.Drawing;

internal ref struct SvgNumbers(ReadOnlySpan<char> text)
{
    private readonly ReadOnlySpan<char> _text = text;
    private int _position;

    internal bool End { get { Skip(); return _position == _text.Length; } }
    internal char Peek { get { Skip(); return _position < _text.Length ? _text[_position] : '\0'; } }
    internal char Take() => _position < _text.Length ? _text[_position++] : throw new InvalidDataException("Incomplete SVG data.");

    internal float Read()
    {
        Skip();
        int start = _position;
        if (Peek is '+' or '-') { _position++; }
        while (_position < _text.Length && char.IsAsciiDigit(_text[_position])) { _position++; }
        if (_position < _text.Length && _text[_position] == '.')
        {
            _position++;
            while (_position < _text.Length && char.IsAsciiDigit(_text[_position])) { _position++; }
        }
        if (_position < _text.Length && _text[_position] is 'e' or 'E')
        {
            _position++;
            if (_position < _text.Length && _text[_position] is '+' or '-') { _position++; }
            while (_position < _text.Length && char.IsAsciiDigit(_text[_position])) { _position++; }
        }
        if (_position == start || !float.TryParse(_text[start.._position], NumberStyles.Float, CultureInfo.InvariantCulture,
            out float value) || !float.IsFinite(value)) { throw new InvalidDataException("Invalid SVG number."); }
        return value;
    }

    internal bool Flag()
    {
        Skip();
        return Take() switch { '0' => false, '1' => true, _ => throw new InvalidDataException("Invalid SVG arc flag.") };
    }

    private void Skip()
    {
        while (_position < _text.Length && (char.IsWhiteSpace(_text[_position]) || _text[_position] == ',')) { _position++; }
    }
}
