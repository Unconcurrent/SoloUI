using System.Runtime.CompilerServices;
using SoloUI.Audio;

namespace SoloUI.Terminal;

internal static class TerminalBell
{
    private static readonly Lazy<SoundClip> _clip = new(CreateClip);
    private static readonly ConditionalWeakTable<Application, BellState> _bells = new();

    internal static void Ring(Application application)
    {
        long now = TimeProvider.System.GetTimestamp();
        var bell = _bells.GetValue(application, static _ => new BellState());
        if (bell.Playing || bell.PreviousRing is long last && TimeProvider.System.GetElapsedTime(last, now).TotalMilliseconds < 120)
        {
            return;
        }
        bell.PreviousRing = now;
        bell.Playing = true;
        application.Dispatcher.Post(async () =>
        {
            try
            {
                if (!application.Audio.SupportsOutput) { return; }
                var result = await application.Audio.PlayAsync(_clip.Value, gain: 0.18f);
                if (result.IsSuccess) { _ = await result.Value.Completion; }
            }
            finally { bell.Playing = false; }
        });
    }

    private sealed class BellState
    {
        internal bool Playing;
        internal long? PreviousRing;
    }

    private static SoundClip CreateClip()
    {
        const int rate = 48_000;
        float[] samples = new float[rate * 7 / 100];
        for (int i = 0; i < samples.Length; i++)
        {
            double rise = Math.Min(1, i / (rate * 0.004));
            double fall = (double)(samples.Length - 1 - i) / samples.Length;
            samples[i] = (float)(Math.Sin(2 * Math.PI * 880 * i / rate) * rise * fall * fall);
        }
        return SoundClip.FromPcm(new PcmFormat(rate, 1), samples);
    }
}
