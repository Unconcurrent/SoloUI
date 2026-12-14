using System.Runtime.InteropServices.JavaScript;
using SoloUI.Audio;

namespace SoloUI.Platform.Browser;

internal sealed partial class BrowserAudioWorker
{
    private readonly Dictionary<int, AudioPlayer> _players = [];
    private readonly Dictionary<(int Player, int Request), CancellationTokenSource> _commands = [];

    [JSExport]
    internal static bool OpenPlayer(int id)
    {
        var host = Current;
        var created = host._audio.CreatePlayer();
        if (!created.IsSuccess) { return false; }
        var player = created.Value;
        host._players.Add(id, player);
        player.PlaybackChanged += (_, _) => ReportPlayer(id, BrowserAudioReply.From(player).Serialize());
        return true;
    }

    [JSExport]
    internal static Task<string> LoadStreamPlayer(int id, int request, string address) =>
        Current.RunPlayerAsync(id, request, async (player, token) =>
        {
            var result = await player.LoadStreamingAsync(new Uri(address), cancellationToken: token);
            return BrowserAudioReply.From(player, result.Error);
        });

    [JSExport]
    internal static Task<string> LoadEncodedPlayer(int id, int request, byte[] bytes, bool repeat) =>
        Current.RunPlayerAsync(id, request, async (player, token) =>
        {
            var stream = new MemoryStream(bytes, writable: false);
            var result = repeat ? await player.LoadRepeatingAsync(stream, token) :
                await player.LoadAsync(stream, leaveOpen: false, cancellationToken: token);
            return BrowserAudioReply.From(player, result.Error);
        });

    [JSExport]
    internal static Task<string> LoadPcmPlayer(int id, int request, int input, int rate, int channels, double duration,
        bool canSeek)
    {
        var host = Current;
        return host.RunPlayerAsync(id, request, async (player, token) =>
        {
            var source = new WorkerPcmSource(host, input, new PcmFormat(rate, channels),
                duration < 0 ? null : TimeSpan.FromSeconds(duration), canSeek);
            var result = await player.LoadPcmAsync(source, leaveOpen: false, cancellationToken: token);
            return BrowserAudioReply.From(player, result.Error);
        });
    }

    [JSExport]
    internal static Task<string> RunPlayer(int id, int request, int action, double value) =>
        Current.RunPlayerAsync(id, request, (player, token) => ExecutePlayerAsync(player, (AudioRemoteCommand)action, value, token));

    private static async ValueTask<BrowserAudioReply> ExecutePlayerAsync(
        AudioPlayer player, AudioRemoteCommand action, double value, CancellationToken token)
    {
        switch (action)
        {
            case AudioRemoteCommand.Play:
                return BrowserAudioReply.From(player, (await player.PlayAsync(token)).Error);
            case AudioRemoteCommand.Stop:
                return BrowserAudioReply.From(player, (await player.StopAsync(token)).Error);
            case AudioRemoteCommand.Seek:
                var seek = await player.SeekAsync(TimeSpan.FromSeconds(value), token);
                return BrowserAudioReply.From(player, seek.Error) with { Landed = seek.IsSuccess ? seek.Value.TotalSeconds : null };
            default:
                throw new ArgumentOutOfRangeException(nameof(action));
        }
    }

    [JSExport]
    internal static void ChangePlayer(int id, int action, double value)
    {
        if (!Current._players.TryGetValue(id, out var player)) { return; }
        if ((AudioRemoteCommand)action == AudioRemoteCommand.Gain) { player.Gain = (float)value; }
        if ((AudioRemoteCommand)action == AudioRemoteCommand.Pause) { player.Pause(); }
    }

    [JSExport]
    internal static void CancelPlayer(int id, int request)
    {
        if (Current._commands.TryGetValue((id, request), out var operation)) { operation.Cancel(); }
    }

    [JSExport]
    internal static async Task ClosePlayer(int id)
    {
        if (Current._players.Remove(id, out var player)) { await player.DisposeAsync(); }
    }

    private async Task<string> RunPlayerAsync(int id, int request,
        Func<AudioPlayer, CancellationToken, ValueTask<BrowserAudioReply>> action)
    {
        if (!_players.TryGetValue(id, out var player))
        {
            return new BrowserAudioReply(BrowserAudioError.Unavailable, "The worker player retired.",
                AudioPlaybackState.Empty, 0, -1, false, 0, 0).Serialize();
        }
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _commands.Add((id, request), lifetime);
        try { return (await action(player, lifetime.Token)).Serialize(); }
        catch (Exception error) when (AudioWork.IsExpected(error)) { return BrowserAudioReply.From(player, error).Serialize(); }
        finally { _commands.Remove((id, request)); }
    }

    [JSImport("reportPlayer", "soloui-audio-worker")]
    private static partial void ReportPlayer(int id, string snapshot);
}
