using System.Globalization;
using System.Net.Http.Headers;

namespace SoloUI.Platform;

internal sealed class WebResourceResponse(int status) : IDisposable
{
    private Stream? _stream;
    private WebResourceTable.Resource? _resource;
    private CancellationTokenSource? _lease;
    private bool _releaseRegistration;
    private long _start;
    private long _position;
    internal int Status { get; } = status;
    internal string Type { get; private init; } = "text/plain";
    internal long? Length { get; private init; } = 0;
    internal bool HasBody { get; private init; }
    internal bool Seekable => _stream?.CanSeek == true;
    internal string? ContentRange { get; private init; }
    internal string? FileName { get; private init; }

    internal IEnumerable<KeyValuePair<string, string>> Headers()
    {
        yield return new("Content-Type", Type);
        yield return new("Cache-Control", "no-store");
        yield return new("Access-Control-Allow-Origin", "null");
        if (Length is long count) { yield return new("Content-Length", count.ToString(CultureInfo.InvariantCulture)); }
        if (Seekable) { yield return new("Accept-Ranges", "bytes"); }
        if (ContentRange is not null) { yield return new("Content-Range", ContentRange); }
        if (FileName is not null)
        {
            yield return new("Content-Disposition", "attachment; filename*=UTF-8''" + Uri.EscapeDataString(FileName));
        }
    }

    internal static WebResourceResponse Create(WebResourceTable.Resource entry, Stream input, CancellationTokenSource lease,
        bool head, string? range)
    {
        long? total = input.CanSeek ? input.Length : entry.Length;
        long start = 0;
        long? length = total;
        int code = 200;
        string? contentRange = null;
        if (!head && input.CanSeek && total is long size && !string.IsNullOrEmpty(range))
        {
            if (TryRange(range, size, out start, out long end))
            {
                code = 206;
                length = end - start + 1;
                contentRange = FormattableString.Invariant($"bytes {start}-{end}/{size}");
            }
            else
            {
                code = 416;
                length = 0;
                contentRange = FormattableString.Invariant($"bytes */{size}");
            }
        }
        return new(code)
        {
            _resource = entry,
            _releaseRegistration = entry.OneTime && !head,
            _stream = input,
            _lease = lease,
            _start = start,
            Type = entry.Type,
            FileName = entry.FileName,
            ContentRange = contentRange,
            Length = length,
            HasBody = !head && length != 0,
        };
    }

    private static bool TryRange(string value, long size, out long start, out long end)
    {
        start = end = 0;
        if (!RangeHeaderValue.TryParse(value, out var header) || header.Ranges.Count != 1 ||
            !string.Equals(header.Unit, "bytes", StringComparison.OrdinalIgnoreCase)) { return false; }
        var slice = header.Ranges.First();
        start = slice.From ?? Math.Max(0, size - slice.To.GetValueOrDefault());
        end = slice.From.HasValue && slice.To is long to ? Math.Min(to, size - 1) : size - 1;
        return start <= end && start < size;
    }

    internal long Seek(long offset, int origin)
    {
        if (!Seekable || Length is not long size) { throw new NotSupportedException(); }
        long next = checked(offset + (origin switch
        {
            0 => 0,
            1 => _position,
            2 => size,
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        }));
        if (next < 0) { throw new IOException("Negative position."); }
        return _position = next;
    }

    // Native synchronous readers run on the engine's I/O thread.
    internal int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty || !HasBody || _stream is not { } input || _resource is not { } entry || _lease is not { } lease) { return 0; }
        var token = lease.Token;
        lock (input)
        {
            try
            {
                token.ThrowIfCancellationRequested();
                if (Length is long length)
                {
                    if (_position >= length) { return 0; }
                    buffer = buffer[..(int)Math.Min(buffer.Length, length - _position)];
                }
                if (input.CanSeek && input.Position != _start + _position) { input.Position = _start + _position; }
                int count = input.Read(buffer);
                if (count == 0 && Length.HasValue) { throw new EndOfStreamException(); }
                _position += count;
                return count;
            }
            catch (Exception failure) when (!token.IsCancellationRequested)
            {
                entry.Report(failure);
                throw;
            }
        }
    }

    internal async ValueTask<int> ReadAsync(Memory<byte> buffer)
    {
        if (buffer.IsEmpty || !HasBody || _stream is not { } input || _resource is not { } entry || _lease is not { } lease) { return 0; }
        var token = lease.Token;
        if (Length is long length)
        {
            if (_position >= length) { return 0; }
            buffer = buffer[..(int)Math.Min(buffer.Length, length - _position)];
        }
        bool shared = input == entry.Shared;
        if (shared) { await entry.Serial.WaitAsync(token); }
        try
        {
            token.ThrowIfCancellationRequested();
            if (input.CanSeek && input.Position != _start + _position) { input.Position = _start + _position; }
            int count = await input.ReadAsync(buffer, token);
            if (count == 0 && Length.HasValue) { throw new EndOfStreamException(); }
            _position += count;
            return count;
        }
        catch (Exception failure) when (!token.IsCancellationRequested)
        {
            entry.Report(failure);
            throw;
        }
        finally { if (shared) { entry.Serial.Release(); } }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _lease, null) is not { } lease) { return; }
        var failures = default(CleanupFailures);
        failures.Capture(lease, static source => source.Cancel());
        lease.Dispose();
        if (_stream is { } stream && stream != _resource?.Shared) { failures.Capture(stream, static input => input.Dispose()); }
        if (_releaseRegistration && _resource is { } entry) { failures.Capture(entry, static resource => resource.Revoke()); }
        failures.ThrowIfAny();
    }
}
