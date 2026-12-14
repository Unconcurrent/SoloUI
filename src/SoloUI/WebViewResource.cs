using SoloUI.Platform;

namespace SoloUI;

/// <summary>A private resource address. Dispose to revoke the link and cancel active requests.</summary>
public sealed class WebViewResource : IDisposable
{
    private WebResourceTable? _owner;

    internal WebViewResource(WebResourceTable owner, string url)
    {
        _owner = owner;
        Url = url;
    }

    /// <summary>Gets the URL to use in this view's inline HTML.</summary>
    public string Url { get; }

    /// <inheritdoc/>
    public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Remove(Url);
}

/// <summary>An application resource failed to open or supply its response.</summary>
/// <param name="Url">Address of the failed resource.</param>
/// <param name="Exception">The original error.</param>
public sealed record WebViewResourceError(string Url, Exception Exception);

/// <summary>Describes how a resource is presented to the embedded page.</summary>
/// <param name="contentType">Media type, for example video/mp4.</param>
public sealed class WebViewResourceOptions(string contentType)
{
    /// <summary>Gets the response media type.</summary>
    public string ContentType { get; } = contentType;

    /// <summary>Gets or sets the suggested download name. Leave unset for inline display.</summary>
    public string? FileName { get; init; }

    /// <summary>Gets or sets the stream byte count when the stream cannot seek.</summary>
    public long? Length { get; init; }

    /// <summary>Gets or sets whether only the first request for a body can use this resource.</summary>
    public bool OneTime { get; init; }
}
