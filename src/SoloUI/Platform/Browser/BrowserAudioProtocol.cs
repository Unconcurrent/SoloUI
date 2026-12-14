using System.Text.Json;
using System.Text.Json.Serialization;
using SoloUI.Audio;

namespace SoloUI.Platform.Browser;

internal enum BrowserAudioError
{
    None, Unavailable, Activation, Canceled, Unsupported, InvalidData, InvalidArgument, Io,
}

internal readonly record struct BrowserAudioReply(BrowserAudioError Error, string? Message, AudioPlaybackState State,
    double Position, double Duration, bool CanSeek, long Item, long Timeline, double? Landed = null, bool Buffering = false)
{
    internal static BrowserAudioReply From(AudioPlayer player, Exception? error = null)
    {
        AudioPlayback playback = player.Playback;
        var failure = error ?? playback.Error;
        return new(ErrorCode(failure), failure?.Message, playback.State, playback.Position.TotalSeconds,
            playback.Duration?.TotalSeconds ?? -1, playback.CanSeek, player.Item, player.TimelineRevision, Buffering: player.IsBuffering);
    }

    internal static BrowserAudioError ErrorCode(Exception? error) => error switch
    {
        null => BrowserAudioError.None,
        AudioActivationRequiredException => BrowserAudioError.Activation,
        OperationCanceledException => BrowserAudioError.Canceled,
        NotSupportedException => BrowserAudioError.Unsupported,
        InvalidDataException => BrowserAudioError.InvalidData,
        ArgumentException => BrowserAudioError.InvalidArgument,
        IOException => BrowserAudioError.Io,
        _ => BrowserAudioError.Unavailable,
    };

    internal static Exception? ToException(BrowserAudioError error, string? message) => error switch
    {
        BrowserAudioError.None => null,
        BrowserAudioError.Activation => new AudioActivationRequiredException(),
        BrowserAudioError.Canceled => new OperationCanceledException(message),
        BrowserAudioError.Unsupported => new NotSupportedException(message),
        BrowserAudioError.InvalidData => new InvalidDataException(message),
        BrowserAudioError.InvalidArgument => new ArgumentException(message),
        BrowserAudioError.Io => new IOException(message),
        _ => new AudioUnavailableException(message ?? "The browser audio worker is unavailable."),
    };

    internal AudioRemoteSnapshot ReadSnapshot() =>
        new(new AudioPlayback(State, ToTime(Position), Duration < 0 ? null : ToTime(Duration), CanSeek,
            ToException(Error, Message))
        { RemoteBuffering = Buffering }, Item, Timeline, Landed is { } landed ? ToTime(landed) : null);

    private static TimeSpan ToTime(double seconds) =>
        seconds >= TimeSpan.MaxValue.TotalSeconds ? TimeSpan.MaxValue : TimeSpan.FromSeconds(seconds);

    internal string Serialize() => JsonSerializer.Serialize(this, BrowserAudioJson.Default.BrowserAudioReply);
    internal static BrowserAudioReply Parse(string text) => JsonSerializer.Deserialize(text, BrowserAudioJson.Default.BrowserAudioReply);
}

[JsonSerializable(typeof(BrowserAudioReply))]
internal sealed partial class BrowserAudioJson : JsonSerializerContext;
