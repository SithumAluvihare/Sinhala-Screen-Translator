namespace SinhalaTranslator.Core.Voice;

/// <summary>
/// Turns captured audio (any rate, any channel count, float samples) into the 16 kHz 16-bit mono
/// 100 ms chunks the Live API expects, with the loudness of each chunk for the level ring.
/// </summary>
public sealed class PcmDownsampler
{
    public const int ChunkSamples = 1600;   // 100 ms at 16 kHz

    private readonly double _step;
    private readonly int _channels;
    private double _pos;
    private double _sum;
    private int _count;
    private short[] _buf = new short[ChunkSamples];
    private int _len;
    private double _sq;

    public PcmDownsampler(int inputRate, int channels)
    {
        if (inputRate < LiveProtocol.InputSampleRate) throw new ArgumentOutOfRangeException(nameof(inputRate));
        _step = inputRate / (double)LiveProtocol.InputSampleRate;
        _channels = Math.Max(1, channels);
    }

    /// <summary>Called with each finished chunk: little-endian PCM bytes, and its RMS level (0 to 1).</summary>
    public event Action<byte[], float>? ChunkReady;

    /// <param name="interleaved">Samples in -1..1, channels interleaved.</param>
    public void Write(ReadOnlySpan<float> interleaved)
    {
        var frames = interleaved.Length / _channels;
        for (var f = 0; f < frames; f++)
        {
            // Mix to mono.
            float s = 0;
            var baseIndex = f * _channels;
            for (var c = 0; c < _channels; c++) s += interleaved[baseIndex + c];
            s /= _channels;

            // Box-filter downsampling: average every `step` input samples.
            _sum += s;
            _count++;
            _pos += 1;
            if (_pos < _step) continue;

            _pos -= _step;
            var v = Math.Clamp(_sum / _count, -1.0, 1.0);
            _sum = 0;
            _count = 0;
            _sq += v * v;
            _buf[_len++] = (short)(v < 0 ? v * 32768 : v * 32767);

            if (_len == ChunkSamples)
            {
                var rms = (float)Math.Sqrt(_sq / ChunkSamples);
                var bytes = new byte[ChunkSamples * 2];
                Buffer.BlockCopy(_buf, 0, bytes, 0, bytes.Length);   // Windows is little-endian
                _buf = new short[ChunkSamples];
                _len = 0;
                _sq = 0;
                ChunkReady?.Invoke(bytes, rms);
            }
        }
    }
}
