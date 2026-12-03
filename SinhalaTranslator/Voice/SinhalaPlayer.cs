using NAudio.CoreAudioApi;
using NAudio.Wave;
using SinhalaTranslator.Core.Voice;

namespace SinhalaTranslator.Voice;

/// <summary>Plays the translated Sinhala speech back to back as it arrives.</summary>
internal sealed class SinhalaPlayer : IDisposable
{
    private readonly object _gate = new();
    private WasapiOut? _output;
    private BufferedWaveProvider? _buffer;
    private VolumeWaveProvider16? _volumeProvider;
    private int _rate;
    private float _volume = 1f;

    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0f, 1f);
            lock (_gate)
                if (_volumeProvider is not null) _volumeProvider.Volume = _volume;
        }
    }

    /// <summary>How much translated speech is waiting to be played, in seconds.</summary>
    public double BacklogSeconds
    {
        get
        {
            lock (_gate) return _buffer?.BufferedDuration.TotalSeconds ?? 0;
        }
    }

    public void Play(AudioChunk chunk)
    {
        lock (_gate)
        {
            if (_output is null || _rate != chunk.SampleRate) Open(chunk.SampleRate);
            _buffer!.AddSamples(chunk.Pcm, 0, chunk.Pcm.Length - chunk.Pcm.Length % 2);
        }
    }

    /// <summary>Drops speech that hasn't played yet (Gemini was interrupted, or speech was turned off).</summary>
    public void Clear()
    {
        lock (_gate) _buffer?.ClearBuffer();
    }

    private void Open(int rate)
    {
        CloseOutput();
        _rate = rate;
        _buffer = new BufferedWaveProvider(new WaveFormat(rate, 16, 1))
        {
            BufferDuration = TimeSpan.FromMinutes(2),
            DiscardOnBufferOverflow = true,
            ReadFully = true,   // keep the device running with silence between sentences
        };
        _volumeProvider = new VolumeWaveProvider16(_buffer) { Volume = _volume };
        _output = new WasapiOut(AudioClientShareMode.Shared, true, 80);
        _output.Init(_volumeProvider);
        _output.Play();
    }

    private void CloseOutput()
    {
        try { _output?.Stop(); } catch (Exception) { /* device gone */ }
        _output?.Dispose();
        _output = null;
        _buffer = null;
        _volumeProvider = null;
    }

    public void Dispose()
    {
        lock (_gate) CloseOutput();
    }
}
