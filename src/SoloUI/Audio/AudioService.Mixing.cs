namespace SoloUI.Audio;

public sealed partial class AudioService
{
    private readonly record struct AudioReadiness(int Frames, int FiniteFrames, int ContinuingFrames);

    private sealed class RenderBlock
    {
        private readonly AudioVoice?[] _voices = new AudioVoice?[_voiceLimit];
        private readonly RenderTrack[] _tracks = new RenderTrack[_playerLimit];
        private float _gain;

        internal void Capture(AudioService service)
        {
            _gain = Volatile.Read(ref service._gain);
            for (int slot = 0; slot < _voices.Length; slot++) { _voices[slot] = service.ReadVoice(slot); }
            for (int slot = 0; slot < _tracks.Length; slot++)
            {
                var player = service.ReadPlayer(slot);
                _tracks[slot] = player?.ActiveRenderLane is { } lane ? new(player, lane, player.RenderGain) : default;
            }
        }

        internal AudioReadiness Readiness()
        {
            int frames = 0;
            int finiteFrames = 0;
            int continuingFrames = int.MaxValue;
            foreach (var voice in _voices)
            {
                if (voice is null) { continue; }
                int available = voice.PreparedFrames;
                frames = Math.Max(frames, available);
                finiteFrames = Math.Max(finiteFrames, available);
            }
            foreach (var track in _tracks)
            {
                if (track.Lane is not { } lane) { continue; }
                var (available, finished) = lane.Prepare();
                frames = Math.Max(frames, available);
                if (finished) { finiteFrames = Math.Max(finiteFrames, available); }
                else { continuingFrames = Math.Min(continuingFrames, available); }
            }
            return new(frames, finiteFrames, continuingFrames);
        }

        internal long? PendingCompletion(int ready, long confirmed)
        {
            // A refill hold can produce a zero-frame iteration while other samples are ready.
            if (ready != 0) { return null; }
            long first = long.MaxValue;
            foreach (var voice in _voices)
            {
                if (voice?.EndFrame is { } fence && fence > confirmed) { first = Math.Min(first, fence); }
            }
            foreach (var track in _tracks)
            {
                if (track.Lane is { Draining: true } lane && lane.MixedThrough > confirmed)
                {
                    first = Math.Min(first, lane.MixedThrough);
                }
            }
            return first == long.MaxValue ? null : first;
        }

        internal int Mix(Span<float> samples, OutputTimeline timeline, Span<float> preview)
        {
            samples.Clear();
            int future = 0;
            foreach (var voice in _voices)
            {
                if (voice is null) { continue; }
                MixVoice(voice, samples, timeline.Submitted);
                if (voice.EndFrame is null) { future = Math.Max(future, PeekVoice(voice, preview)); }
            }
            foreach (var track in _tracks)
            {
                if (track is not { Player: { } player, Lane: { } lane }) { continue; }
                int frames = lane.Mix(samples, timeline.Submitted, track.Gain);
                if (frames != 0) { timeline.Register(player, lane, frames); }
                future = Math.Max(future, lane.Peek(preview, track.Gain));
            }
            ScaleDry(samples);
            ScaleDry(preview[..(future * 2)]);
            return future;
        }

        private void ScaleDry(Span<float> samples)
        {
            for (int i = 0; i < samples.Length; i++)
            {
                float value = samples[i] * _gain;
                samples[i] = float.IsNaN(value) ? 0 : Math.Clamp(value, -float.MaxValue, float.MaxValue);
            }
        }

        private readonly record struct RenderTrack(AudioPlayer? Player, AudioPlayer.RenderLane? Lane, float Gain);
    }

    private static void MixVoice(AudioVoice voice, Span<float> output, long startFrame)
    {
        if (voice.EndFrame is not null) { return; }
        int frames = PeekVoice(voice, output);
        voice.FramesMixed += frames;
        if (frames != 0) { voice.MixedThrough = startFrame + frames; }
        if (voice.Kernel.SourceFrame(voice.FramesMixed) >= voice.Clip.Samples.Length / voice.Clip.Format.Channels)
        {
            voice.EndFrame = startFrame + frames;
        }
    }

    private static int PeekVoice(AudioVoice voice, Span<float> output)
    {
        var samples = voice.Clip.Samples.AsSpan();
        int channels = voice.Clip.Format.Channels;
        long frame = voice.FramesMixed;
        int i = 0;
        for (; i < output.Length / 2 && voice.Kernel.SourceFrame(frame) < samples.Length / channels; i++, frame++)
        {
            float left = voice.Kernel.Sample(samples, frame, 0, channels, 0) * voice.Gain;
            output[i * 2] += left;
            output[i * 2 + 1] += channels == 1 ? left : voice.Kernel.Sample(samples, frame, 0, channels, 1) * voice.Gain;
        }
        return i;
    }

    private sealed class OutputTimeline
    {
        private readonly Queue<OutputRange> _ranges = new(512);
        internal long Submitted { get; private set; }
        internal long Confirmed { get; private set; }

        internal void Register(AudioPlayer player, AudioPlayer.RenderLane lane, int frames)
        {
            if (_ranges.Count == 512)
            {
                throw new AudioUnavailableException("The audio route stopped confirming its output queue.");
            }
            _ranges.Enqueue(new OutputRange(player, lane, Submitted, frames));
        }

        internal void Submit(int frames) => Submitted += frames;

        internal void ConfirmPosition(long consumed)
        {
            long previous = Confirmed;
            Confirmed = Math.Clamp(consumed, Confirmed, Submitted);
            int ranges = _ranges.Count;
            for (int i = 0; i < ranges; i++)
            {
                var item = _ranges.Dequeue();
                if (!item.Player.Owns(item.Lane)) { continue; }
                long end = item.Start + item.Frames;
                long played = Math.Max(0, Math.Min(Confirmed, end) - Math.Max(previous, item.Start));
                if (played != 0) { item.Lane.Confirm((int)played); }
                if (end > Confirmed) { _ranges.Enqueue(item); }
            }
        }

        private readonly record struct OutputRange(AudioPlayer Player, AudioPlayer.RenderLane Lane, long Start, int Frames);
    }
}
