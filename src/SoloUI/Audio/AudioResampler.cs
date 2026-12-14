namespace SoloUI.Audio;

internal sealed class AudioResampler
{
    private const int _phases = 128;
    internal const int Radius = 12;
    private readonly float[]? _weights;
    private readonly int _inputRate;
    private readonly int _outputRate;

    internal AudioResampler(int inputRate, int outputRate)
    {
        _inputRate = inputRate;
        _outputRate = outputRate;
        if (inputRate == outputRate) { return; }
        _weights = new float[_phases * Radius * 2];
        double cutoff = 0.94 * Math.Min(1d, (double)outputRate / inputRate);
        for (int phase = 0; phase < _phases; phase++)
        {
            int offset = phase * Radius * 2;
            double sum = 0;
            for (int tap = 0; tap < Radius * 2; tap++)
            {
                double x = tap - Radius + 1 - (double)phase / _phases;
                double sinc = x == 0 ? cutoff : Math.Sin(Math.PI * cutoff * x) / (Math.PI * x);
                float weight = (float)(sinc * (0.5 + 0.5 * Math.Cos(Math.PI * x / Radius)));
                _weights[offset + tap] = weight;
                sum += weight;
            }
            for (int tap = 0; tap < Radius * 2; tap++) { _weights[offset + tap] /= (float)sum; }
        }
    }

    internal long SourceFrame(long frame) => frame * _inputRate / _outputRate;
    internal int Lookahead => _weights is null ? 0 : Radius;

    internal float Sample(ReadOnlySpan<float> samples, long frame, long firstFrame, int channels, int channel)
    {
        long basis = frame * _inputRate;
        long index = basis / _outputRate - firstFrame;
        if (_weights is null) { return Read(samples, index, channels, channel); }
        int phase = (int)((basis % _outputRate) * _phases / _outputRate);
        int offset = phase * Radius * 2;
        float value = 0;
        for (int tap = 0; tap < Radius * 2; tap++)
        {
            value += _weights[offset + tap] * Read(samples, index - Radius + 1 + tap, channels, channel);
        }
        return value;
    }

    private static float Read(ReadOnlySpan<float> samples, long frame, int channels, int channel)
    {
        long index = frame * channels + channel;
        if (index < 0 || index >= samples.Length) { return 0; }
        float sample = samples[(int)index];
        return float.IsFinite(sample) ? sample : 0;
    }
}
