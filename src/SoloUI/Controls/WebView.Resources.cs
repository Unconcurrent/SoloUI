using SoloUI.Platform;

namespace SoloUI.Controls;

public sealed partial class WebView
{
    private readonly WebResourceTable _resources;
    private readonly UIEvent<WebViewResourceError> _resourceFailed;

    /// <summary>Reports opening or reading a registered document resource that failed.</summary>
    public event UIHandler<WebViewResourceError> ResourceFailed
    {
        add => _resourceFailed.Add(value);
        remove => _resourceFailed.Remove(value);
    }

    /// <summary>Provides a private resource for HTML loaded into this view. The view takes ownership of the stream.</summary>
    /// <param name="stream">Readable stream. A non-seekable stream can supply only one response.</param>
    /// <param name="options">Media type and delivery options.</param>
    /// <returns>The address and registration lifetime.</returns>
    public WebViewResource RegisterResource(Stream stream, WebViewResourceOptions options)
    {
        VerifyMutable();
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead) { throw new ArgumentException("The stream must be readable.", nameof(stream)); }
        return _resources.Add(stream, null, options.ContentType, options.FileName,
            options.OneTime || !stream.CanSeek, options.Length);
    }

    /// <summary>Opens a fresh owned stream for each request, including each seek.</summary>
    /// <param name="open">Factory that observes request cancellation. Return a readable stream.</param>
    /// <param name="options">Media type and delivery options.</param>
    /// <returns>The address and registration lifetime.</returns>
    public WebViewResource RegisterResource(Func<CancellationToken, ValueTask<Stream>> open,
        WebViewResourceOptions options)
    {
        VerifyMutable();
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(open);
        return _resources.Add(null, open, options.ContentType, options.FileName, options.OneTime, options.Length);
    }

    /// <summary>Opens a fresh stream for each request. Use the token overload for cancellable work.</summary>
    /// <param name="open">Factory returning an owned readable stream.</param>
    /// <param name="options">Media type and delivery options.</param>
    /// <returns>The address and registration lifetime.</returns>
    public WebViewResource RegisterResource(Func<ValueTask<Stream>> open,
        WebViewResourceOptions options)
    {
        ArgumentNullException.ThrowIfNull(open);
        return RegisterResource(_ => open(), options);
    }

    private void ReportResourceError(WebViewResourceError error)
    {
        var site = _site;
        if (site is null) { return; }
        _ = site.Application.Posts.TryPost(new PostedWork(() =>
        {
            if (site.IsCurrent) { _resourceFailed.Raise(error); }
            return default;
        }));
    }
}
