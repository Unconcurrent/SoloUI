using System.Buffers.Binary;
using System.Text;

namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsServices : IMimeClipboard
{
    private const string _plainMime = "text/plain";
    private const string _pngMime = "image/png";
    private static readonly UTF8Encoding _clipboardEncoding = new(false, true);

    public IMimeClipboard MimeClipboard => this;
    bool IMimeClipboard.SupportsPrimary => false;

    ValueTask<Result<IReadOnlyDictionary<string, byte[]>, Exception>> IMimeClipboard.ReadAsync(
        bool primary, IReadOnlyList<string> formats)
    {
        var request = new MimeRead(platform.ServiceWindow, formats);
        platform.Enqueue(request);
        return request.Completion;
    }

    Result<ClipboardUnavailableException> IMimeClipboard.Set(bool primary, IReadOnlyDictionary<string, byte[]> formats)
    {
        nint text = 0, png = 0;
        uint pngFormat = 0;
        if (formats.TryGetValue(_plainMime, out var textBytes) ||
            formats.TryGetValue("text/plain;charset=utf-8", out textBytes))
        {
            try
            {
                string value = _clipboardEncoding.GetString(textBytes);
                if (value.Contains('\0', StringComparison.Ordinal)) { return new(MimeUnavailable()); }
                text = AllocateText(NormalizeClipboardLines(value));
            }
            catch (DecoderFallbackException) { return new(MimeUnavailable()); }
            if (text == 0) { return new(MimeUnavailable()); }
        }
        try
        {
            if (formats.TryGetValue(_pngMime, out var bytes))
            {
                pngFormat = Win32.RegisterClipboardFormat("PNG");
                if (pngFormat == 0 || ReadPngLength(bytes) != bytes.Length) { return new(MimeUnavailable()); }
                png = AllocateBytes(bytes);
                if (png == 0) { return new(MimeUnavailable()); }
            }
            if ((text == 0 && png == 0) || Win32.OpenClipboard(platform.ServiceWindow) == 0) { return new(MimeUnavailable()); }
            try
            {
                return Win32.EmptyClipboard() != 0 && PublishClipboard(UnicodeText, ref text) && PublishClipboard(pngFormat, ref png)
                    ? default : new(MimeUnavailable());
            }
            finally { _ = Win32.CloseClipboard(); }
        }
        finally
        {
            if (text != 0) { _ = Win32.GlobalFree(text); }
            if (png != 0) { _ = Win32.GlobalFree(png); }
        }
    }

    private static bool PublishClipboard(uint format, ref nint memory)
    {
        if (memory == 0) { return true; }
        if (Win32.SetClipboardData(format, memory) == 0) { return false; }
        memory = 0;
        return true;
    }

    private static ClipboardUnavailableException MimeUnavailable() => new("Windows could not complete the clipboard transfer.");

    private static unsafe nint AllocateBytes(ReadOnlySpan<byte> bytes)
    {
        nint memory = Win32.GlobalAlloc(2, (nuint)bytes.Length);
        if (memory == 0) { return 0; }
        nint pointer = Win32.GlobalLock(memory);
        if (pointer == 0) { _ = Win32.GlobalFree(memory); return 0; }
        bytes.CopyTo(new Span<byte>((void*)pointer, bytes.Length));
        _ = Win32.GlobalUnlock(memory);
        return memory;
    }

    private static unsafe byte[]? ReadClipboardPng(nint memory)
    {
        var size = Win32.GlobalSize(memory);
        if (size < 20 || size > 64 * 1024 * 1024) { return null; }
        nint pointer = Win32.GlobalLock(memory);
        if (pointer == 0) { return null; }
        try
        {
            var bytes = new ReadOnlySpan<byte>((void*)pointer, (int)size);
            int length = ReadPngLength(bytes);
            return length > 0 ? bytes[..length].ToArray() : null;
        }
        finally { _ = Win32.GlobalUnlock(memory); }
    }

    // GlobalSize can include allocator padding after the PNG IEND chunk.
    internal static int ReadPngLength(ReadOnlySpan<byte> bytes)
    {
        if (!bytes.StartsWith<byte>([137, 80, 78, 71, 13, 10, 26, 10])) { return 0; }
        int start = 8;
        if (bytes.Length < 33 || !bytes.Slice(12, 4).SequenceEqual("IHDR"u8) ||
            BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(8, 4)) != 13) { return 0; }
        while (bytes.Length - start >= 12)
        {
            var chunk = bytes[start..];
            uint length = BinaryPrimitives.ReadUInt32BigEndian(chunk);
            if (length > chunk.Length - 12) { return 0; }
            start += (int)length + 12;
            if (chunk.Slice(4, 4).SequenceEqual("IEND"u8)) { return length == 0 ? start : 0; }
        }
        return 0;
    }

    private sealed class MimeRead(nint owner, IReadOnlyList<string> requested) : WindowsPlatform.NativeOperation
    {
        private readonly TaskCompletionSource<Result<IReadOnlyDictionary<string, byte[]>, Exception>> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal ValueTask<Result<IReadOnlyDictionary<string, byte[]>, Exception>> Completion => new(_completion.Task);
        internal override bool CanRun => true;

        internal override void Run()
        {
            if (Win32.OpenClipboard(owner) == 0)
            {
                _completion.SetResult(new(MimeUnavailable()));
                return;
            }
            try { _completion.SetResult(ReadFormats()); }
            finally { _ = Win32.CloseClipboard(); }
        }

        private Result<IReadOnlyDictionary<string, byte[]>, Exception> ReadFormats()
        {
            var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            uint pngFormat = Win32.RegisterClipboardFormat("PNG");
            bool listing = requested.Count == 0;
            var formats = listing ? [_plainMime, _pngMime] : requested;
            foreach (string mime in formats)
            {
                uint format = mime switch
                {
                    _plainMime or "text/plain;charset=utf-8" => UnicodeText,
                    _pngMime => pngFormat,
                    _ => 0,
                };
                if (format == 0 || Win32.IsClipboardFormatAvailable(format) == 0) { continue; }
                if (listing) { result[mime] = []; continue; }
                nint memory = Win32.GetClipboardData(format);
                if (memory == 0) { return new(MimeUnavailable()); }
                var bytes = format == UnicodeText ? ReadTextBytes(memory) : ReadClipboardPng(memory);
                if (bytes is null) { return new(MimeUnavailable()); }
                result[mime] = bytes;
            }
            return new(result);
        }

        private static byte[]? ReadTextBytes(nint memory)
        {
            if (Win32.GlobalSize(memory) > 128 * 1024 * 1024 || ReadText(memory) is not { } text) { return null; }
            return Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n", StringComparison.Ordinal));
        }

        internal override void CancelPending() => _completion.TrySetResult(new(new OperationCanceledException()));
        internal override void CancelActive() { }
    }
}
