using System.Runtime.InteropServices;

namespace SoloUI.Platform.X11;

internal sealed partial class X11Clipboard
{
    private static readonly string[] _mimeFormats =
        ["text/plain", "text/plain;charset=utf-8", "text/html", "text/uri-list", "image/png", "image/jpeg", "image/gif"];
    private static readonly System.Text.UTF8Encoding _mimeUtf8 = new(false, true);

    bool IMimeClipboard.SupportsPrimary => !_disposed;

    Result<ClipboardUnavailableException> IMimeClipboard.Set(bool primary, IReadOnlyDictionary<string, byte[]> formats)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var result = new Dictionary<uint, byte[]>();
        foreach (var (name, value) in formats)
        {
            if (!_mimeFormats.Contains(name, StringComparer.Ordinal)) { continue; }
            if (name is "text/plain" or "text/plain;charset=utf-8")
            {
                try
                {
                    foreach (var (atom, data) in TextFormats(_mimeUtf8.GetString(value)))
                    {
                        result.TryAdd(atom, atom == 31 ? data : value);
                    }
                }
                catch (System.Text.DecoderFallbackException error)
                {
                    return new(new ClipboardUnavailableException("Clipboard text is not valid UTF-8.", error));
                }
            }
            result[_atoms[name]] = value;
        }
        return result.Count > 0 ? Own(SelectionAtom(primary), Window, result, 0)
            : new(new ClipboardUnavailableException("The X11 clipboard has no supported format in the offer."));
    }

    async ValueTask<Result<IReadOnlyDictionary<string, byte[]>, Exception>> IMimeClipboard.ReadAsync(
        bool primary, IReadOnlyList<string> formats)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        uint selection = SelectionAtom(primary);
        var targets = await ReadRaw(selection, [_atoms["TARGETS"]]);
        if (!targets.IsSuccess) { return new(targets.Error); }
        var supported = MemoryMarshal.Cast<byte, uint>(targets.Value.AsSpan()).ToArray();
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (formats.Count == 0) { formats = _mimeFormats; }
        bool enumerate = ReferenceEquals(formats, _mimeFormats);
        foreach (string mime in formats)
        {
            if (!_mimeFormats.Contains(mime, StringComparer.Ordinal)) { continue; }
            uint target = _atoms[mime];
            if (mime is "text/plain" or "text/plain;charset=utf-8" && !supported.Contains(target))
            {
                target = supported.Contains(_atoms["UTF8_STRING"]) ? _atoms["UTF8_STRING"] : 31;
            }
            if (!supported.Contains(target)) { continue; }
            if (enumerate) { result[mime] = []; continue; }
            var read = await ReadRaw(selection, [target]);
            if (!read.IsSuccess) { return new(read.Error); }
            result[mime] = target == 31 ? _mimeUtf8.GetBytes(System.Text.Encoding.Latin1.GetString(read.Value)) : read.Value;
        }
        return new(result);
    }

    private uint SelectionAtom(bool primary) => _atoms[primary ? "PRIMARY" : "CLIPBOARD"];

    private ValueTask<Result<byte[], ClipboardUnavailableException>> ReadRaw(uint selection, uint[] targets)
    {
        var created = X11SelectionRead.Create(_connection, _atoms, selection, targets, 0, _time, raw: true);
        if (!created.IsSuccess) { return new(new Result<byte[], ClipboardUnavailableException>(created.Error)); }
        _reads.Add(created.Value);
        return created.Value.RawCompletion;
    }
}
