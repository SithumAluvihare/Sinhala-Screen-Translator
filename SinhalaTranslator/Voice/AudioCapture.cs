using NAudio.CoreAudioApi;
using NAudio.Wave;
using SinhalaTranslator.Core.Voice;

namespace SinhalaTranslator.Voice;

public enum VoiceSource { ComputerSound, Microphone }

/// <summary>
/// Records the microphone or the computer's sound and delivers 100 ms chunks of 16 kHz mono PCM,
/// ready for the Live API.
/// </summary>
internal sealed class AudioCapture : IDisposable
{
    private IWaveIn? _naudio;
    private ProcessLoopbackCapture? _process;
    private PcmDownsampler? _downsampler;
    private WaveFormat? _format;
    private float[] _floats = Array.Empty<float>();
    private volatile bool _disposed;
    private volatile float _gain = 1f;

    /// <summary>
    /// Boost applied to recorded computer sound. While other apps are turned down so the Sinhala can be heard,
    /// the recording is boosted by the same amount, so Gemini still hears the English at full volume.
    /// </summary>
    public float Gain
    {
        get => _gain;
        set => _gain = Math.Clamp(value, 1f, 20f);
    }

    /// <summary>16 kHz 16-bit mono PCM and its loudness (0 to 1). Raised on a capture thread.</summary>
    public event Action<byte[], float>? Chunk;

    /// <summary>Capture ended without being asked to (device unplugged, access removed).</summary>
    public event Action<Exception?>? Failed;

    /// <summary>False when computer sound had to use the older capture that also hears this app's own voice.</summary>
    public bool ExcludesOwnVoice { get; private set; } = true;

    public async Task StartAsync(VoiceSource source)
    {
        if (source == VoiceSource.ComputerSound)
        {
            try
            {
                var capture = new ProcessLoopbackCapture();
                capture.DataAvailable += (buffer, bytes) => OnPcm16(buffer, bytes, ProcessLoopbackCapture.SampleRate, ProcessLoopbackCapture.Channels);
                capture.Stopped += OnStopped;
                _process = capture;
                await capture.StartAsync().ConfigureAwait(false);
                return;
            }
            catch (Exception)
            {
                // Older Windows 10: fall back to recording everything, including our own voice.
                // The Live API is told not to repeat Sinhala, so the echo mostly stays silent.
                _process?.Dispose();
                _process = null;
                ExcludesOwnVoice = false;
                StartNAudio(new WasapiLoopbackCapture());
                return;
            }
        }

        StartNAudio(new WasapiCapture(WasapiCapture.GetDefaultCaptureDevice(), true, 50));
    }

    private void StartNAudio(IWaveIn capture)
    {
        _naudio = capture;
        _format = capture.WaveFormat;
        _downsampler = new PcmDownsampler(_format.SampleRate, _format.Channels);
        _downsampler.ChunkReady += (pcm, rms) => Chunk?.Invoke(pcm, rms);
        capture.DataAvailable += (_, e) => OnNAudioData(e.Buffer, e.BytesRecorded);
        capture.RecordingStopped += (_, e) => OnStopped(e.Exception);
        capture.StartRecording();
    }

    private void OnPcm16(byte[] buffer, int bytes, int rate, int channels)
    {
        if (_disposed) return;
        if (_downsampler is null)
        {
            _downsampler = new PcmDownsampler(rate, channels);
            _downsampler.ChunkReady += (pcm, rms) => Chunk?.Invoke(pcm, rms);
        }
        var samples = bytes / 2;
        EnsureFloats(samples);
        var gain = _gain;
        for (var i = 0; i < samples; i++)
            _floats[i] = BitConverter.ToInt16(buffer, i * 2) / 32768f * gain;
        _downsampler.Write(_floats.AsSpan(0, samples));
    }

    private void OnNAudioData(byte[] buffer, int bytes)
    {
        if (_disposed || _format is null || _downsampler is null || bytes == 0) return;

        var bits = _format.BitsPerSample;
        var isFloat = _format.Encoding == WaveFormatEncoding.IeeeFloat ||
                      (_format is WaveFormatExtensible ext && ext.SubFormat == NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT);
        var bytesPerSample = bits / 8;
        if (bytesPerSample == 0) return;
        var samples = bytes / bytesPerSample;
        EnsureFloats(samples);
        var gain = _gain;

        for (var i = 0; i < samples; i++)
        {
            var o = i * bytesPerSample;
            _floats[i] = (isFloat, bits) switch
            {
                (true, 32) => BitConverter.ToSingle(buffer, o),
                (false, 16) => BitConverter.ToInt16(buffer, o) / 32768f,
                (false, 24) => ((buffer[o] << 8 | buffer[o + 1] << 16 | buffer[o + 2] << 24) >> 8) / 8388608f,
                (false, 32) => BitConverter.ToInt32(buffer, o) / 2147483648f,
                _ => 0f,
            } * gain;
        }
        _downsampler.Write(_floats.AsSpan(0, samples));
    }

    private void EnsureFloats(int samples)
    {
        if (_floats.Length < samples) _floats = new float[samples];
    }

    private void OnStopped(Exception? error)
    {
        if (!_disposed) Failed?.Invoke(error);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _naudio?.StopRecording(); } catch (Exception) { /* already stopped */ }
        _naudio?.Dispose();
        _process?.Dispose();
        _naudio = null;
        _process = null;
    }
}
