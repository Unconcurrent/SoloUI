namespace SoloUI.Inspection;

public sealed partial class InspectorSession
{
    /// <summary>Serves newline-delimited requests over caller-owned text streams in an opted-in development process.</summary>
    /// <param name="requests">The input transport.</param>
    /// <param name="replies">The output transport.</param>
    /// <param name="cancellationToken">Stops waiting for another request.</param>
    /// <returns>A task that ends at input EOF, cancellation or application retirement.</returns>
    /// <remarks>
    /// Start on the running UI thread so asynchronous transport continuations return through its dispatcher.
    /// The method creates no listener, thread or endpoint and does not own the streams.
    /// </remarks>
    public async ValueTask ServeAsync(TextReader requests, TextWriter replies, CancellationToken cancellationToken = default)
    {
        Verify();
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(replies);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        try
        {
            while (!_disposed && _application.IsRunning && await requests.ReadLineAsync(lifetime.Token) is { } request)
            {
                string result = await ExecuteAsync(request);
                await replies.WriteLineAsync(result.AsMemory(), lifetime.Token);
                await replies.FlushAsync(lifetime.Token);
            }
        }
        catch (OperationCanceledException) when (_disposed) { }
    }
}
