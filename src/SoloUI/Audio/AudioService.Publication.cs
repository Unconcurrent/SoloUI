namespace SoloUI.Audio;

public sealed partial class AudioService
{
    private int _progressPosted;

    private AudioVoice? ReadVoice(int slot) => Volatile.Read(ref _voices[slot]);
    private AudioPlayer? ReadPlayer(int slot) => Volatile.Read(ref _players[slot]);

    private void CompleteVoice(AudioVoice voice, Result<bool, Exception> result)
    {
        int slot = voice.OutputSlot;
        if (slot >= 0 && ReferenceEquals(Interlocked.CompareExchange(ref _voices[slot], null, voice), voice))
        {
            voice.Complete(result);
        }
    }

    internal bool HasPlaybackProgress => Volatile.Read(ref _progressPosted) != 0;

    // The application consumes one coalesced slot on the dispatcher after a platform wake.
    internal void SchedulePlaybackProgress()
    {
        if (Interlocked.CompareExchange(ref _progressPosted, 1, 0) == 0 && !Volatile.Read(ref _ended))
        {
            _host.WakePlaybackProgress();
        }
    }

    internal void PublishPlaybackProgress()
    {
        Interlocked.Exchange(ref _progressPosted, 0);
        for (int slot = 0; slot < _players.Length; slot++)
        {
            if (ReadPlayer(slot) is { HasRenderProgress: true } player &&
                !_host.RunPlaybackProgress(new PostedWork(player.PublishRenderProgress)))
            {
                return;
            }
        }
    }
}
