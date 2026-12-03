using System.Windows.Threading;
using SinhalaTranslator.Core.Voice;

namespace SinhalaTranslator.Voice;

/// <summary>
/// Runs the Sinhala voice feature: records the chosen source, streams it to Gemini, plays the Sinhala
/// speech and keeps the transcript. Every event is raised on the UI thread.
/// </summary>
public sealed class VoiceController : IDisposable
{
    private readonly Dispatcher _ui;
    private readonly SinhalaPlayer _player = new();
    private readonly SoundDucker _ducker = new();
    private readonly DispatcherTimer _ticker;
    private readonly DateTime _clockStart = DateTime.UtcNow;
    private LiveTranslator? _translator;
    private AudioCapture? _capture;
    private bool _starting;
    private float _level;

    public VoiceController(Dispatcher ui)
    {
        _ui = ui;
        _ticker = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => Tick(), ui);
    }

    public Transcript Transcript { get; } = new();
    public LagMeter Lag { get; } = new();

    public bool IsRunning => _starting || _translator?.IsRunning == true;
    public VoiceStatus Status { get; private set; } = VoiceStatus.Stopped;
    public VoiceSource Source { get; private set; }

    /// <summary>When false, the Sinhala transcript still appears but nothing is played.</summary>
    public bool SpeakSinhala { get; set; } = true;

    public float Volume
    {
        get => _player.Volume;
        set => _player.Volume = value;
    }

    /// <summary>
    /// How loud other apps play while the Sinhala voice speaks, from 0.1 to 1 (1 = don't lower them).
    /// Only used with computer sound.
    /// </summary>
    public float DuckLevel { get; set; } = DefaultDuckLevel;

    public const float DefaultDuckLevel = 0.2f;
    public const float MinDuckLevel = 0.1f;

    /// <summary>False when computer sound capture also hears this app's own voice (older Windows 10).</summary>
    public bool ExcludesOwnVoice { get; private set; } = true;

    public event Action<VoiceStatus, string>? StatusChanged;

    /// <summary>The turn that changed, or null when the transcript was cleared or a turn removed.</summary>
    public event Action<TranscriptTurn?>? TranscriptChanged;

    /// <summary>Smoothed input loudness (0 to 1), about ten times a second.</summary>
    public event Action<float>? LevelChanged;

    public event Action? LagChanged;

    public async Task StartAsync(string apiKey, string? model, VoiceSource source)
    {
        if (IsRunning) return;
        _starting = true;
        Source = source;
        Lag.Reset();

        var translator = new LiveTranslator(() => new LiveSession(apiKey, model));
        translator.StatusChanged += (status, message) => _ui.BeginInvoke(() => OnStatus(translator, status, message));
        translator.Message += OnMessage;
        _translator = translator;

        // Connect to Google while the audio device starts.
        translator.Start();

        var capture = new AudioCapture();
        capture.Chunk += (pcm, rms) =>
        {
            translator.SendAudio(pcm);
            _ui.BeginInvoke(() => SetLevel(rms));
        };
        capture.Failed += error => _ui.BeginInvoke(() =>
        {
            if (!ReferenceEquals(_capture, capture)) return;
            Stop();
            Fail(source == VoiceSource.Microphone
                ? "The microphone stopped. Check it's plugged in, then start again."
                : "Computer sound recording stopped. Start again.");
        });

        try
        {
            await capture.StartAsync(source);
            _capture = capture;
            ExcludesOwnVoice = source == VoiceSource.Microphone || capture.ExcludesOwnVoice;
            _ticker.Start();
        }
        catch (Exception ex)
        {
            capture.Dispose();
            translator.Stop();
            _translator = null;
            Fail(source == VoiceSource.Microphone ? MicrophoneProblem(ex) : "Couldn't record the computer's sound. " + ex.Message);
        }
        finally
        {
            _starting = false;
        }
    }

    public void Stop()
    {
        _ticker.Stop();
        RestoreOtherApps();
        var capture = _capture;
        _capture = null;
        capture?.Dispose();
        _translator?.Stop();
        _translator = null;
        _player.Clear();
        Lag.Reset();
        SetLevel(0, force: true);
        if (Transcript.Finish()) TranscriptChanged?.Invoke(Transcript.Turns.Count > 0 ? Transcript.Turns[^1] : null);
        LagChanged?.Invoke();
    }

    public void ClearTranscript()
    {
        Transcript.Finish();
        Transcript.Clear();
        TranscriptChanged?.Invoke(null);
    }

    private void Fail(string message)
    {
        Status = VoiceStatus.Error;
        StatusChanged?.Invoke(VoiceStatus.Error, message);
    }

    private void OnStatus(LiveTranslator source, VoiceStatus status, string message)
    {
        if (!ReferenceEquals(source, _translator) && status != VoiceStatus.Error) return;
        if (status == VoiceStatus.Error && ReferenceEquals(source, _translator))
        {
            // The connection gave up (bad key, quota...): stop recording too.
            _ticker.Stop();
            RestoreOtherApps();
            _capture?.Dispose();
            _capture = null;
            _translator = null;
            _player.Clear();
            Transcript.Finish();
        }
        Status = status;
        StatusChanged?.Invoke(status, message);
    }

    private void OnMessage(LiveMessage message)
    {
        // Audio goes straight to the player from the network thread; text goes to the UI thread.
        if (message.Interrupted) _player.Clear();
        if (SpeakSinhala)
            foreach (var chunk in message.Audio) _player.Play(chunk);

        if (message.InputText is null && message.OutputText is null && !message.TurnComplete) return;
        _ui.BeginInvoke(() =>
        {
            var now = DateTime.UtcNow;
            TranscriptTurn? changed = null;
            if (message.InputText is not null) changed = Transcript.AppendEnglish(message.InputText, now);
            if (message.OutputText is not null) changed = Transcript.AppendSinhala(message.OutputText, now);
            if (message.TurnComplete && Transcript.Finish())
                changed = Transcript.Turns.Count > 0 ? Transcript.Turns[^1] : null;
            TranscriptChanged?.Invoke(changed);
        });
    }

    private void Tick()
    {
        if (Transcript.Tick(DateTime.UtcNow))
            TranscriptChanged?.Invoke(Transcript.Turns.Count > 0 ? Transcript.Turns[^1] : null);

        var backlog = _player.BacklogSeconds;
        Lag.Add((DateTime.UtcNow - _clockStart).TotalSeconds, backlog);
        LagChanged?.Invoke();
        UpdateDucking(speaking: SpeakSinhala && backlog > 0.05);

        // Let the level ring fall back when no audio is arriving (computer sound is silent).
        SetLevel(0);
    }

    /// <summary>Lowers other apps quickly when Sinhala starts, and brings them back gently when it stops.</summary>
    private void UpdateDucking(bool speaking)
    {
        var capture = _capture;
        if (capture is null || Source != VoiceSource.ComputerSound || DuckLevel >= 0.999f)
        {
            if (_ducker.Level < 1f) RestoreOtherApps();
            return;
        }

        var target = speaking ? Math.Max(MinDuckLevel, DuckLevel) : 1f;
        var current = _ducker.Level;
        var next = target < current ? target : Math.Min(1f, current + 0.15f);   // about a second to come back
        if (Math.Abs(next - current) < 0.001f) return;

        _ducker.Apply(next);
        capture.Gain = 1f / _ducker.Level;
    }

    private void RestoreOtherApps()
    {
        _ducker.Restore();
        if (_capture is not null) _capture.Gain = 1f;
    }

    private void SetLevel(float rms, bool force = false)
    {
        var target = Math.Min(1f, rms * 7);
        _level = force ? 0 : target > _level ? target : _level * 0.8f + target * 0.2f;
        LevelChanged?.Invoke(_level);
    }

    private static string MicrophoneProblem(Exception ex) =>
        ex is UnauthorizedAccessException || ex.HResult == unchecked((int)0x80070005)
            ? "Windows is blocking the microphone. Turn on microphone access in Windows Settings > Privacy & security > Microphone."
            : ex.HResult == unchecked((int)0x80070490) || ex is InvalidOperationException
                ? "No microphone found. Plug one in, then start again."
                : "Couldn't start the microphone. " + ex.Message;

    public void Dispose()
    {
        Stop();
        _ducker.Dispose();
        _player.Dispose();
    }
}
