using System.Net;
using System.Net.Http.Headers;

namespace SoloUI.Audio;

// Keep one window of compressed input. A server ignoring Range can still stream sequentially.
internal sealed class AudioRanges(Uri address) : IDisposable
{
    private static readonly HttpClient _client = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly byte[] _window = new byte[128 * 1024];
    private long _start;
    private int _size;
    private HttpResponseMessage? _response;
    private Stream? _stream;
    private long _next;
    private bool _sequential;

    internal async ValueTask ReadAsync(long position, Memory<byte> destination, CancellationToken token)
    {
        while (!destination.IsEmpty)
        {
            token.ThrowIfCancellationRequested();
            long index = position - _start;
            if (index < 0 || index >= _size)
            {
                await FillAsync(position, token);
                continue;
            }
            int count = Math.Min(_size - (int)index, destination.Length);
            _window.AsMemory((int)index, count).CopyTo(destination);
            destination = destination[count..];
            position += count;
        }
    }

    private async ValueTask FillAsync(long position, CancellationToken token)
    {
        _size = 0;
        try
        {
            if (_stream is null || position != _next && (!_sequential || position < _next))
            {
                Dispose();
                using var request = new HttpRequestMessage(HttpMethod.Get, address);
                if (!_sequential) { request.Headers.Range = new RangeHeaderValue(position, checked(position + _window.Length - 1)); }
                _response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                _response.EnsureSuccessStatusCode();
                if (_response.StatusCode == HttpStatusCode.PartialContent)
                {
                    if (_response.Content.Headers.ContentRange?.From != position)
                    {
                        throw new InvalidDataException("Unexpected start of the audio range.");
                    }
                    _next = position;
                }
                else
                {
                    _sequential = true;
                    _next = 0;
                }
                _stream = await _response.Content.ReadAsStreamAsync(token);
            }
            while (_next < position)
            {
                int skipped = await _stream.ReadAsync(_window.AsMemory(0, (int)Math.Min(_window.Length, position - _next)), token);
                if (skipped == 0) { throw new EndOfStreamException(); }
                _next += skipped;
            }
            _start = position;
            _size = await _stream.ReadAsync(_window, token);
            if (_size == 0)
            {
                if (_sequential || _response?.Content.Headers.ContentRange is not { From: long from, Length: long total }
                    || position <= from || position >= total) { throw new EndOfStreamException(); }
                Dispose();
                return;
            }
            _next += _size;
        }
        catch (HttpRequestException error)
        {
            Dispose();
            throw new IOException("Cannot read the audio stream.", error);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _response?.Dispose();
        _response = null;
        _stream = null;
    }
}
