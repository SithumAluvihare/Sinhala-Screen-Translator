namespace SinhalaTranslator.Core.Voice;

public enum VoiceStatus { Stopped, Connecting, Live, Reconnecting, Error }

/// <summary>
/// Keeps English-to-Sinhala speech translation running for as long as the student wants:
/// replaces a session before Google ends it (no gap on long lectures), retries network drops with
/// back-off, and stops with a clear message on key, model or quota problems.
/// </summary>
public sealed class LiveTranslator
{
    public const int MaxRetries = 5;
    public static readonly TimeSpan DrainTime = TimeSpan.FromSeconds(4);

    private readonly Func<ILiveSession> _openSession;
    private readonly Func<TimeSpan, Action, IDisposable?> _schedule;
    private readonly object _gate = new();

    private ILiveSession? _active;   // receives our audio
    private ILiveSession? _next;     // a replacement being prepared
    private bool _running;
    private int _retries;
    private int _generation;

    /// <param name="openSession">Creates a new, not yet started session.</param>
    /// <param name="schedule">Runs an action after a delay. Tests pass a manual clock.</param>
    public LiveTranslator(Func<ILiveSession> openSession, Func<TimeSpan, Action, IDisposable?>? schedule = null)
    {
        _openSession = openSession;
        _schedule = schedule ?? DefaultSchedule;
    }

    public event Action<VoiceStatus, string>? StatusChanged;

    /// <summary>Transcript text and translated speech, from the active session or one finishing its last words.</summary>
    public event Action<LiveMessage>? Message;

    public bool IsRunning { get { lock (_gate) return _running; } }

    public VoiceStatus Status { get; private set; } = VoiceStatus.Stopped;

    public void Start()
    {
        lock (_gate)
        {
            if (_running) return;
            _running = true;
            _retries = 0;
            _generation++;
            SetStatus(VoiceStatus.Connecting, "Connecting…");
            _active = Open();
        }
    }

    public void Stop() => Stop(VoiceStatus.Stopped, "");

    /// <summary>Stops because something outside the connection failed (for example the microphone).</summary>
    public void Fail(string message) => Stop(VoiceStatus.Error, message);

    private void Stop(VoiceStatus status, string message)
    {
        lock (_gate)
        {
            var wasRunning = _running;
            _running = false;
            _generation++;
            _active?.Close("stopped");
            _next?.Close("stopped");
            _active = _next = null;
            if (wasRunning || status == VoiceStatus.Error) SetStatus(status, message);
        }
    }

    /// <summary>Sends a 100 ms chunk of 16 kHz audio. Dropped while connecting.</summary>
    public bool SendAudio(byte[] pcm16k)
    {
        ILiveSession? session;
        lock (_gate) session = _running ? _active : null;
        return session is { State: LiveSessionState.Ready } && session.TrySendAudio(pcm16k);
    }

    private ILiveSession Open()
    {
        var session = _openSession();
        session.Ready += OnReady;
        session.GoingAway += OnGoingAway;
        session.Message += OnMessage;
        session.Closed += OnClosed;
        session.Start();
        return session;
    }

    private void OnReady(ILiveSession session)
    {
        lock (_gate)
        {
            if (!_running)
            {
                session.Close("not running");
                return;
            }
            if (ReferenceEquals(session, _next))
            {
                // Switch audio to the new session; let the old one finish its last words.
                var old = _active;
                _active = session;
                _next = null;
                if (old is not null && old.State != LiveSessionState.Closed)
                {
                    old.BeginDrain();
                    _schedule(DrainTime, () => old.Close("replaced"));
                }
            }
            if (ReferenceEquals(session, _active))
            {
                _retries = 0;
                SetStatus(VoiceStatus.Live, "");
            }
        }
    }

    private void OnGoingAway(ILiveSession session)
    {
        lock (_gate)
        {
            if (_running && ReferenceEquals(session, _active) && _next is null) _next = Open();
        }
    }

    private void OnMessage(ILiveSession session, LiveMessage message)
    {
        lock (_gate)
        {
            if (!_running || session.State == LiveSessionState.Closed) return;
        }
        Message?.Invoke(message);
    }

    private void OnClosed(ILiveSession session, CloseInfo info)
    {
        lock (_gate)
        {
            if (ReferenceEquals(session, _next))
            {
                _next = null;
                if (info.Fatal && _running) FailLocked(info.Message);
                return;   // the active session is still working
            }
            if (!ReferenceEquals(session, _active)) return;   // an old, replaced session
            _active = null;
            if (!_running) return;

            if (info.Fatal)
            {
                FailLocked(info.Message);
                return;
            }

            // A replacement was already on its way; promote it.
            if (_next is not null)
            {
                _active = _next;
                _next = null;
                if (_active.State == LiveSessionState.Ready)
                {
                    _retries = 0;
                    SetStatus(VoiceStatus.Live, "");
                }
                else
                {
                    SetStatus(VoiceStatus.Reconnecting, "Reconnecting…");
                }
                return;
            }

            if (_retries >= MaxRetries)
            {
                FailLocked(info.Message.Length > 0 ? info.Message : "Lost the connection to Gemini. Check your internet and try again.");
                return;
            }

            _retries++;
            var delay = RetryDelay(_retries);
            SetStatus(VoiceStatus.Reconnecting, "Connection dropped. Reconnecting…");
            var generation = _generation;
            _schedule(delay, () =>
            {
                lock (_gate)
                {
                    if (_running && generation == _generation && _active is null) _active = Open();
                }
            });
        }
    }

    /// <summary>0.4 s, 0.8 s, 1.6 s… up to 8 s.</summary>
    public static TimeSpan RetryDelay(int attempt) =>
        TimeSpan.FromMilliseconds(Math.Min(8000, 400 * Math.Pow(2, attempt - 1)));

    private void FailLocked(string message)
    {
        _running = false;
        _generation++;
        _active?.Close("failed");
        _next?.Close("failed");
        _active = _next = null;
        SetStatus(VoiceStatus.Error, message);
    }

    private void SetStatus(VoiceStatus status, string message)
    {
        Status = status;
        StatusChanged?.Invoke(status, message);
    }

    private static IDisposable? DefaultSchedule(TimeSpan delay, Action action)
    {
        _ = Task.Delay(delay).ContinueWith(_ => action(), TaskScheduler.Default);
        return null;
    }
}
