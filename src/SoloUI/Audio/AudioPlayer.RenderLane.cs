namespace SoloUI.Audio;

public sealed partial class AudioPlayer
{
    // A lane belongs to one source timeline. Only the render owner advances or rewinds its cursors.
    internal sealed class RenderLane(AudioReadBuffer buffer, Task? producer)
    {
        private long _confirmed;
        private long _played;
        internal long Confirmed => Volatile.Read(ref _confirmed);
        internal long LastPublished { get; set; }
        internal bool Draining { get; set; }
        internal long MixedThrough { get; private set; }
        internal Exception? Error { get; private set; }

        internal (int Frames, bool Finished) Prepare()
        {
            if (Draining) { return (0, true); }
            bool finished = buffer.Finished;
            int frames = buffer.ReadyFrames;
            if (finished && frames == 0) { Mix(Span<float>.Empty, 0, 0); }
            return (frames, finished);
        }

        internal int Mix(Span<float> output, long startFrame, float gain)
        {
            if (Draining) { return 0; }
            var (frames, ready, failure) = buffer.Mix(output, gain);
            if (frames != 0) { MixedThrough = startFrame + frames; }
            if (ready)
            {
                Draining = true;
                Error = failure ?? producer?.Exception?.GetBaseException();
            }
            return frames;
        }

        internal int Peek(Span<float> output, float gain) => Draining ? 0 : buffer.Peek(output, gain);

        internal void Confirm(int frames)
        {
            buffer.Confirm(frames);
            _played += frames;
        }

        internal long PublishPosition()
        {
            if (_confirmed != _played) { Volatile.Write(ref _confirmed, _played); }
            return _played;
        }

        internal void Rewind()
        {
            buffer.RewindOutput();
            Draining = false;
            MixedThrough = 0;
        }
    }
}
