using System.Buffers;

namespace SoloUI.Audio;

// Only the output owner advances the envelope or retains a submitted window.
internal sealed class AudioOverloadProtection : IDisposable
{
    internal const int Lookahead = 96;
    private const int _past = 5;
    private const int _forecast = 90;
    private const int _channels = 2;
    private static readonly double _ceiling = Math.Pow(10, -1.25 / 20);
    private static readonly double _quietRelease = Math.Exp(-1 / (AudioReadBuffer.Rate * .005));
    private static readonly double[] _release = Enumerable.Range(0, 601)
        .Select(i => Math.Exp(-1 / (AudioReadBuffer.Rate * .001 * (6 + 18 * i / 600d)))).ToArray();

    // ITU-R BS.1770-5 Annex 2, 48-tap, four-phase interpolation.
    private static ReadOnlySpan<double> Filter =>
    [
        .001708984375, -.0291748046875, -.0189208984375, -.00830078125,
        .010986328125, .029296875, .0330810546875, .014892578125,
        -.0196533203125, -.0517578125, -.0582275390625, -.026611328125,
        .033203125, .089111328125, .1015625, .047607421875,
        -.0594482421875, -.16650390625, -.2003173828125, -.102294921875,
        .1373291015625, .465087890625, .77978515625, .97216796875,
        .97216796875, .77978515625, .465087890625, .1373291015625,
        -.102294921875, -.2003173828125, -.16650390625, -.0594482421875,
        .047607421875, .1015625, .089111328125, .033203125,
        -.026611328125, -.0582275390625, -.0517578125, -.0196533203125,
        .014892578125, .0330810546875, .029296875, .010986328125,
        -.00830078125, -.0189208984375, -.0291748046875, .001708984375,
    ];

    private readonly float[] _preview = new float[Lookahead * _channels];
    private readonly float[] _previous = new float[_past * _channels];
    private readonly float[] _confirmedPrevious = new float[_past * _channels];
    private readonly Queue<Window> _windows = new();
    private double[] _peaks = [];
    private double[] _demands = [];
    private double _reduction;
    private double _confirmedReduction;

    internal void Configure(int blockFrames)
    {
        int size = blockFrames + _forecast;
        if (_peaks.Length >= size) { return; }
        _peaks = new double[size];
        _demands = new double[size];
    }

    internal Span<float> ClearPreview()
    {
        _preview.AsSpan().Clear();
        return _preview;
    }

    internal void Protect(Span<float> samples, int future, long start)
    {
        int frames = samples.Length / _channels;
        int length = _channels * (_past + frames + future);
        float[] dry = ArrayPool<float>.Shared.Rent(length);
        try
        {
            _previous.CopyTo(dry, 0);
            samples.CopyTo(dry.AsSpan(_previous.Length));
            _preview.AsSpan(0, future * _channels).CopyTo(dry.AsSpan(_previous.Length + samples.Length));
            double initial = _reduction;
            _reduction = Render(dry.AsSpan(0, length), frames, initial, samples);
            dry.AsSpan(samples.Length, _previous.Length).CopyTo(_previous);
            _windows.Enqueue(new Window(start, frames, length, dry, initial, _reduction));
        }
        catch
        {
            ArrayPool<float>.Shared.Return(dry);
            throw;
        }
    }

    internal void Confirm(long confirmed)
    {
        while (_windows.TryPeek(out var window) && window.Start + window.Frames <= confirmed)
        {
            _confirmedReduction = window.Final;
            window.Dry.AsSpan(window.Frames * _channels, _previous.Length).CopyTo(_confirmedPrevious);
            DiscardFirst();
        }
    }

    internal void Rewind(long confirmed)
    {
        Confirm(confirmed);
        _reduction = _confirmedReduction;
        _confirmedPrevious.CopyTo(_previous, 0);
        if (_windows.TryPeek(out var window) && window.Start < confirmed)
        {
            int frames = (int)(confirmed - window.Start);
            _reduction = Render(window.Dry.AsSpan(0, window.Length), frames, window.Initial, []);
            window.Dry.AsSpan(frames * _channels, _previous.Length).CopyTo(_previous);
        }
        _confirmedReduction = _reduction;
        _previous.CopyTo(_confirmedPrevious, 0);
        Dispose();
    }

    public void Dispose()
    {
        while (_windows.Count != 0) { DiscardFirst(); }
    }

    private void DiscardFirst() => ArrayPool<float>.Shared.Return(_windows.Dequeue().Dry);

    private double Render(ReadOnlySpan<float> dry, int frames, double reduction, Span<float> output)
    {
        // The largest absolute phase sum is below 2.023. These windows remain below the detector ceiling.
        if (reduction == 0 && IsQuiet(dry))
        {
            if (!output.IsEmpty) { dry.Slice(_past * _channels, output.Length).CopyTo(output); }
            return 0;
        }
        int check = Math.Min(dry.Length / _channels - _past, frames + _forecast);
        for (int frame = 0; frame < check; frame++)
        {
            double peak = Peak(dry, frame);
            _peaks[frame] = peak;
            _demands[frame] = peak > _ceiling ? 20 * Math.Log10(peak / _ceiling) : 0;
        }
        for (int frame = 0; frame < frames; frame++)
        {
            double maximum = _peaks[frame];
            double needed = _demands[frame];
            int end = Math.Min(_forecast, check - frame - 1);
            for (int ahead = 1; ahead <= end; ahead++)
            {
                maximum = Math.Max(maximum, _peaks[frame + ahead]);
                needed = Math.Max(needed, _demands[frame + ahead] * (1 - (double)ahead / _forecast));
            }
            double decay = maximum <= .5 ? _quietRelease : _release[Math.Min(600, (int)(reduction * 100))];
            reduction = Math.Max(needed, reduction * decay);
            if (reduction < .01 && needed == 0) { reduction = 0; }
            if (output.IsEmpty) { continue; }
            int i = frame * _channels;
            double gain = reduction == 0 ? 1 : Math.Pow(10, -reduction / 20);
            output[i] = (float)(dry[i + _past * _channels] * gain);
            output[i + 1] = (float)(dry[i + 1 + _past * _channels] * gain);
        }
        return reduction;
    }

    private static bool IsQuiet(ReadOnlySpan<float> dry)
    {
        foreach (float sample in dry)
        {
            if (Math.Abs(sample) > .42f) { return false; }
        }
        return true;
    }

    private static double Peak(ReadOnlySpan<float> dry, int frame)
    {
        int index = (frame + _past) * _channels;
        double peak = Math.Max(Math.Abs(dry[index]), Math.Abs(dry[index + 1]));
        var filter = Filter;
        for (int phase = 0; phase < 4; phase++)
        {
            double left = 0, right = 0;
            int input = index + 12;
            for (int tap = phase; tap < filter.Length; tap += 4, input -= _channels)
            {
                if (input >= dry.Length) { continue; }
                left += filter[tap] * dry[input];
                right += filter[tap] * dry[input + 1];
            }
            peak = Math.Max(peak, Math.Max(Math.Abs(left), Math.Abs(right)));
        }
        return peak;
    }

    private readonly record struct Window(long Start, int Frames, int Length, float[] Dry, double Initial, double Final);
}
