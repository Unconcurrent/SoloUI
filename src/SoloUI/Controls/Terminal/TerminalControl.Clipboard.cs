using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using SoloUI.Platform;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private const string _clipboardText = "text/plain";
    private const int _clipboardChunk = 4096;
    private const int _clipboardLimit = 64 * 1024 * 1024;
    private ClipboardWrite? _clipboardWrite;
    private CancellationTokenSource? _clipboardRead;
    private string? _pastePassword;
    private long _pastePasswordTime;
    private int _clipboardRevision;

    /// <summary>Reads text from the hosting application's clipboard and sends it as terminal input.</summary>
    public async ValueTask PasteAsync()
    {
        VerifyMutable();
        if (_outputComplete || _transport is not { } transport ||
            Window is not { Host.Application: { } application } window) { return; }
        if (_parser.ClipboardPasteEvents && SupportsTerminalClipboard())
        {
            await ReportMimePasteAsync(window, transport, application.RunningServices);
            return;
        }
        var clip = await application.Clipboard.GetTextAsync();
        if (!clip.IsSuccess || IsDisposed || Window != window || !ReferenceEquals(transport, _transport)) { return; }
        string text = clip.Value.ReplaceLineEndings("\r");
        if (_parser.BracketedPaste)
        {
            text = "\u001b[200~" + text.Replace("\u001b[201~", "", StringComparison.Ordinal) + "\u001b[201~";
        }
        await Send(text);
    }

    private bool SupportsTerminalClipboard() =>
        Window?.Host?.Application.RunningServices is { } services &&
        (services.MimeClipboard is not null || services.Capabilities.ClipboardText);

    private void ResetTerminalClipboard()
    {
        _clipboardWrite = null;
        _pastePassword = null;
        _clipboardRevision++;
        var read = _clipboardRead;
        _clipboardRead = null;
        read?.Cancel();
    }

    private void CancelTerminalClipboardWrite() => _clipboardWrite = null;

    private void HandleClipboardCommand(int protocol, string command)
    {
        if (_outputComplete || Window is not { Host.Application: { } application } owner ||
            _transport is not { } transport) { return; }
        var access = new ClipboardAccess(owner, transport, application.RunningServices, _clipboardRevision);
        int separator = command.IndexOf(';', StringComparison.Ordinal);
        string payload = separator < 0 ? string.Empty : command[(separator + 1)..];
        string header = separator < 0 ? command : command[..separator];
        if (protocol == 52)
        {
            HandleTextClipboard(access, header, payload);
            return;
        }
        var metadata = ParseNoticeMetadata(header);
        var request = new ClipboardRequest(metadata.GetValueOrDefault("id", string.Empty), metadata.GetValueOrDefault("loc") == "primary");
        switch (metadata.GetValueOrDefault("type"))
        {
            case "read":
                var mimeRequest = payload.Length > 0 ? payload : metadata.GetValueOrDefault("mime", string.Empty);
                if (ReadMimeNames(mimeRequest, allowList: true) is { } formats)
                {
                    QueueClipboardRead(access, request, formats, metadata.GetValueOrDefault("pw"));
                }
                break;
            case "write":
                BeginClipboardWrite(access, request, payload);
                break;
            case "wdata":
                ApplyClipboardData(access, request, metadata.GetValueOrDefault("mime"), payload);
                break;
            case "walias":
                ApplyClipboardAlias(request, metadata.GetValueOrDefault("mime"), payload);
                break;
        }
    }

    private void HandleTextClipboard(ClipboardAccess access, string selection, string payload)
    {
        bool primary = selection == "p";
        if (selection is not ("" or "c" or "p") || !access.Supports(primary)) { return; }
        if (payload == "?")
        {
            QueueClipboardRead(access, new("", primary, selection), [_clipboardText], null);
        }
        else if (DecodeClipboardBase64(payload) is { } data)
        {
            if (primary) { _ = access.Services.MimeClipboard?.Set(true, new Dictionary<string, byte[]> { [_clipboardText] = data }); }
            else { _ = SetClipboardText(access.Services, data); }
        }
    }

    private void BeginClipboardWrite(ClipboardAccess access, ClipboardRequest request, string payload)
    {
        if (_clipboardWrite is { } current && current.Request.Id != request.Id)
        {
            SendClipboardStatus("write", request, "EBUSY");
            return;
        }
        _clipboardWrite = null;
        if (!access.Supports(request.Primary)) { SendClipboardStatus("write", request, "ENOSYS"); }
        else if (payload.Length != 0) { SendClipboardStatus("write", request, "EINVAL"); }
        else { _clipboardWrite = new(request); }
    }

    private void ApplyClipboardData(ClipboardAccess access, ClipboardRequest request, string? encodedMime, string payload)
    {
        if (_clipboardWrite is not { } write || !write.Matches(request)) { return; }
        if (encodedMime is null && payload.Length == 0)
        {
            _clipboardWrite = null;
            if (write.Build() is not { } formats)
            {
                SendClipboardStatus("write", write.Request, "EINVAL");
                return;
            }
            var result = access.Services.MimeClipboard is { } mime
                ? mime.Set(write.Request.Primary, formats)
                : formats.TryGetValue(_clipboardText, out var text) ? SetClipboardText(access.Services, text)
                    : new(new ClipboardUnavailableException("This clipboard provider accepts only plain text."));
            SendClipboardStatus("write", write.Request, result.IsSuccess ? "DONE" : "EIO");
            return;
        }
        string? name = ReadMimeName(encodedMime);
        string? error = name is null ? "EINVAL" : write.Append(name, payload);
        if (error is not null) { FailClipboardWrite(write, error); }
    }

    private void ApplyClipboardAlias(ClipboardRequest request, string? encodedMime, string payload)
    {
        if (_clipboardWrite is not { } write || !write.Matches(request)) { return; }
        if (ReadMimeName(encodedMime) is not { } mime || ReadMimeNames(payload, allowList: false) is not { } aliases ||
            !write.Alias(mime, aliases))
        {
            FailClipboardWrite(write, "EINVAL");
        }
    }

    private void FailClipboardWrite(ClipboardWrite write, string error)
    {
        _clipboardWrite = null;
        SendClipboardStatus("write", write.Request, error);
    }

    private void QueueClipboardRead(ClipboardAccess access, ClipboardRequest request, string[] formats, string? password)
    {
        if (!access.Supports(request.Primary)) { SendClipboardFailure(request, "ENOSYS"); return; }
        if (_clipboardRead is not null) { SendClipboardFailure(request, "EBUSY"); return; }
        if (access.Owner.Host?.Application is { } application)
        {
            var read = new CancellationTokenSource();
            _clipboardRead = read;
            application.Dispatcher.Post(() => ReadTerminalClipboardAsync(access, request, formats, password, read));
        }
    }

    private async ValueTask ReadTerminalClipboardAsync(ClipboardAccess access, ClipboardRequest request, string[] formats,
        string? password, CancellationTokenSource read)
    {
        try
        {
            if (!ClipboardSourceLive(access)) { return; }
            IPlatformSurface? dialogOwner = null;
            if (formats.Length > 0 && !ConsumePastePassword(access, request, password))
            {
                dialogOwner = access.Owner.Host?.Native;
                if (!await ApproveClipboardRead(access.Owner))
                {
                    if (ClipboardSourceLive(access)) { SendClipboardFailure(request, "EPERM"); }
                    return;
                }
                if (!ReferenceEquals(dialogOwner, access.Owner.Host?.Native)) { return; }
            }
            if (!ClipboardSourceLive(access)) { return; }
            var result = await access.ReadAsync(request.Primary, formats, dialogOwner, read.Token);
            if (!ClipboardSourceLive(access) ||
                (dialogOwner is not null && !ReferenceEquals(dialogOwner, access.Owner.Host?.Native))) { return; }
            if (!result.IsSuccess) { SendClipboardFailure(request, "EBUSY"); return; }
            if (request.Osc52Selection is { } selection)
            {
                var data = result.Value.GetValueOrDefault(_clipboardText) ?? [];
                SendReply($"\u001b]52;{selection};{Convert.ToBase64String(data)}\u001b\\");
                return;
            }
            await SendClipboardData(access, request, result.Value, formats.Length == 0);
        }
        finally
        {
            if (ReferenceEquals(_clipboardRead, read)) { _clipboardRead = null; }
            read.Dispose();
        }
    }

    internal virtual async ValueTask<bool> ApproveClipboardRead(Window owner)
    {
        if (!HasKeyboardFocus || owner.Host?.IsActive != true) { return false; }
        var result = await MessageDialog.ShowAsync(owner, "Allow the program in this terminal pane to read the clipboard?",
            new MessageDialogOptions { Title = "Read Clipboard", Buttons = MessageDialogButtons.YesNo }, preferCancel: true);
        return result.IsSuccess && result.Value == DialogResult.Yes;
    }

    private async ValueTask ReportMimePasteAsync(Window window, ITerminalTransport transport, IPlatformServices services)
    {
        var access = new ClipboardAccess(window, transport, services, _clipboardRevision);
        _pastePassword = null;
        var result = await access.ReadAsync(false, []);
        if (!result.IsSuccess || !ClipboardSourceLive(access) || !_parser.ClipboardPasteEvents) { return; }
        _pastePassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        _pastePasswordTime = Environment.TickCount64;
        OnTerminalInput();
        await SendClipboardData(access, new("", false), result.Value, enumerate: true, _pastePassword);
    }

    private bool ConsumePastePassword(ClipboardAccess access, ClipboardRequest request, string? password)
    {
        if (request.Primary || request.Osc52Selection is not null || password is null || password != _pastePassword) { return false; }
        _pastePassword = null;
        return Environment.TickCount64 - _pastePasswordTime <= 10_000 && access.Owner.Host?.IsActive == true && HasKeyboardFocus;
    }

    private bool ClipboardSourceLive(ClipboardAccess access) =>
        !_outputComplete && !IsDisposed && _clipboardRevision == access.Revision &&
        Window == access.Owner && ReferenceEquals(access.Transport, _transport);

    private async ValueTask SendClipboardData(ClipboardAccess access, ClipboardRequest request,
        IReadOnlyDictionary<string, byte[]> result, bool enumerate, string? password = null)
    {
        string prefix = ClipboardPrefix("read", request);
        string grant = password is null ? string.Empty : $":pw={password}";
        await SendTransport(Encoding.UTF8.GetBytes($"{prefix}:status=OK{grant}\u001b\\"));
        if (enumerate)
        {
            var list = Encoding.ASCII.GetBytes(string.Join(' ', result.Keys.Where(IsMimeName)));
            await SendMimeChunks(access, prefix, ".", list);
        }
        else
        {
            foreach (var (mime, bytes) in result)
            {
                if (!ClipboardSourceLive(access)) { return; }
                await SendMimeChunks(access, prefix, mime, bytes);
            }
        }
        if (ClipboardSourceLive(access)) { await SendTransport(Encoding.UTF8.GetBytes($"{prefix}:status=DONE\u001b\\")); }
    }

    private async ValueTask SendMimeChunks(ClipboardAccess access, string prefix, string mime, byte[] bytes)
    {
        string header = $"{prefix}:status=DATA:mime={Convert.ToBase64String(Encoding.ASCII.GetBytes(mime))};";
        for (int offset = 0; offset < bytes.Length || offset == 0; offset += _clipboardChunk)
        {
            if (!ClipboardSourceLive(access)) { return; }
            int length = Math.Min(_clipboardChunk, bytes.Length - offset);
            string payload = Convert.ToBase64String(bytes, offset, length);
            await SendTransport(Encoding.UTF8.GetBytes($"{header}{payload}\u001b\\"));
        }
    }

    private void SendClipboardFailure(ClipboardRequest request, string status)
    {
        if (request.Osc52Selection is { } selection) { SendReply($"\u001b]52;{selection};\u001b\\"); }
        else { SendClipboardStatus("read", request, status); }
    }

    private void SendClipboardStatus(string operation, ClipboardRequest request, string status) =>
        SendReply($"{ClipboardPrefix(operation, request)}:status={status}\u001b\\");

    private static string ClipboardPrefix(string operation, ClipboardRequest request)
    {
        string identity = string.Concat(request.Id.Where(IsNoticeIdentifier));
        string id = identity.Length == 0 ? string.Empty : ":id=" + identity;
        return $"\u001b]5522;type={operation}{id}";
    }

    private static Result<ClipboardUnavailableException> SetClipboardText(IPlatformServices services, byte[] data)
    {
        try { return services.SetClipboardText(_statusUtf8.GetString(data)); }
        catch (DecoderFallbackException error)
        {
            return new(new ClipboardUnavailableException("Clipboard text is not valid UTF-8.", error));
        }
    }

    private static string? ReadMimeName(string? value) =>
        value is not null && DecodeClipboardBase64(value) is { } bytes && Encoding.ASCII.GetString(bytes) is { } name &&
        IsMimeName(name) ? name : null;

    private static bool IsMimeName(string name) =>
        name.Length is > 2 and <= 192 && name.IndexOf('/', StringComparison.Ordinal) is > 0 && name[^1] != '/' &&
        name.All(static value => char.IsAsciiLetterOrDigit(value) || value is '/' or '-' or '+' or '.' or '_' or ';' or '=');

    private static string[]? ReadMimeNames(string value, bool allowList)
    {
        if (DecodeClipboardBase64(value) is not { Length: > 0 } bytes) { return null; }
        string decoded = Encoding.ASCII.GetString(bytes);
        if (decoded == "." && allowList) { return []; }
        string[] names = decoded.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return names.Length is > 0 and <= 32 && names.All(IsMimeName) ? names : null;
    }

    private static bool IsClipboardBase64(char value) => char.IsAsciiLetterOrDigit(value) || value is '+' or '/' or '=';

    private static byte[]? DecodeClipboardBase64(string value)
    {
        if (value.Length % 4 != 0 || !value.All(IsClipboardBase64)) { return null; }
        try { return Convert.FromBase64String(value); }
        catch (FormatException) { return null; }
    }

    private readonly record struct ClipboardRequest(string Id, bool Primary, string? Osc52Selection = null);

    private readonly record struct ClipboardAccess(Window Owner, ITerminalTransport Transport, IPlatformServices Services, int Revision)
    {
        internal bool Supports(bool primary) => primary ? Services.MimeClipboard?.SupportsPrimary == true
            : Services.MimeClipboard is not null || Services.Capabilities.ClipboardText;

        internal async ValueTask<Result<IReadOnlyDictionary<string, byte[]>, Exception>> ReadAsync(bool primary,
            string[] requested, IPlatformSurface? dialogOwner = null, CancellationToken cancellationToken = default)
        {
            if (Services.MimeClipboard is { } mime) { return await mime.ReadAsync(primary, requested); }
            var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            if (requested.Length == 0 || requested.Contains(_clipboardText, StringComparer.Ordinal))
            {
                var text = dialogOwner is null
                    ? await Services.GetClipboardTextAsync(cancellationToken)
                    : await Services.GetClipboardTextAfterDialogAsync(dialogOwner, cancellationToken);
                if (!text.IsSuccess) { return new(text.Error); }
                if (text.Value.Length > 0) { result[_clipboardText] = requested.Length == 0 ? [] : Encoding.UTF8.GetBytes(text.Value); }
            }
            return new(result);
        }
    }

    private sealed class ClipboardWrite(ClipboardRequest request)
    {
        private readonly Dictionary<string, byte[]> _data = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _aliases = new(StringComparer.Ordinal);
        private ArrayBufferWriter<byte>? _current;
        private string? _mime;
        private string _remainder = string.Empty;
        private bool _padded;
        private int _size;

        internal ClipboardRequest Request { get; } = request;
        internal bool Matches(ClipboardRequest packet) => packet.Id.Length == 0 || packet.Id == Request.Id;

        internal string? Append(string name, string payload)
        {
            if (_mime != name)
            {
                if (!EndType() || _data.ContainsKey(name) || _data.Count >= 32) { return "EINVAL"; }
                _current = new();
                _mime = name;
                _padded = false;
            }
            if (_current is not { } current || (_padded && payload.Length != 0) || !payload.All(IsClipboardBase64)) { return "EINVAL"; }
            string input = _remainder + payload;
            int complete = input.Length / 4 * 4;
            _remainder = input[complete..];
            if (complete == 0) { return null; }
            var encoded = input.AsSpan(0, complete);
            int maximum = complete / 4 * 3;
            if (encoded[^1] == '=') { maximum -= encoded[^2] == '=' ? 2 : 1; }
            if (maximum > _clipboardLimit - _size) { return "EFBIG"; }
            if (!Convert.TryFromBase64Chars(encoded, current.GetSpan(maximum), out int bytes))
            {
                return "EINVAL";
            }
            _padded |= input[complete - 1] == '=';
            if (_padded && _remainder.Length != 0) { return "EINVAL"; }
            current.Advance(bytes);
            _size += bytes;
            return null;
        }

        internal bool Alias(string mime, string[] aliases)
        {
            if (_aliases.Count + aliases.Length > 32) { return false; }
            foreach (string alias in aliases) { _aliases[alias] = mime; }
            return true;
        }

        internal Dictionary<string, byte[]>? Build()
        {
            if (!EndType() || _data.Count == 0) { return null; }
            foreach (var (alias, mime) in _aliases)
            {
                if (!_data.TryGetValue(mime, out var data)) { return null; }
                _data.TryAdd(alias, data);
            }
            return _data;
        }

        private bool EndType()
        {
            if (_remainder.Length != 0) { return false; }
            if (_mime is { } mime && _current is { } current) { _data[mime] = current.WrittenSpan.ToArray(); }
            return true;
        }
    }
}
