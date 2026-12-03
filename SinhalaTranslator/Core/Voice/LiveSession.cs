using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;

namespace SinhalaTranslator.Core.Voice;

public enum LiveSessionState { Connecting, Ready, Draining, Closed }

/// <summary>One connection to the Gemini Live API. Events may arrive on any thread.</summary>
public interface ILiveSession
{
    LiveSessionState State { get; }

    /// <summary>Google accepted the setup; audio can be sent.</summary>
    event Action<ILiveSession>? Ready;

    /// <summary>Google warned that this session will end soon.</summary>
    event Action<ILiveSession>? GoingAway;

    event Action<ILiveSession, LiveMessage>? Message;

    /// <summary>The server or the network ended the session. Not raised after <see cref="Close"/>.</summary>
    event Action<ILiveSession, CloseInfo>? Closed;

    void Start();

    /// <summary>Queues a chunk of 16 kHz audio. False if the session isn't ready or the network is backed up.</summary>
    bool TrySendAudio(byte[] pcm16k);

    /// <summary>Stop sending audio but keep receiving, so its last words still arrive.</summary>
    void BeginDrain();

    void Close(string why);
}

/// <summary>A Live API session over a real WebSocket.</summary>
public sealed class LiveSession : ILiveSession
{
    private const int MaxQueuedChunks = 50;   // 5 s of audio; newer audio is dropped beyond this

    private readonly Uri _uri;
    private readonly string _apiKey;
    private readonly string _setupJson;
    private readonly ClientWebSocket _socket = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Channel<string> _outgoing = Channel.CreateBounded<string>(
        new BoundedChannelOptions(MaxQueuedChunks) { SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite });
    private int _state = (int)LiveSessionState.Connecting;
    private int _closedByUs;

    public LiveSession(string apiKey, string? model, string? targetLanguage = LiveProtocol.DefaultTarget)
    {
        _apiKey = apiKey;
        _uri = LiveProtocol.BuildUri(apiKey);
        _setupJson = LiveProtocol.BuildSetup(model, targetLanguage);
        _socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
    }

    public LiveSessionState State => (LiveSessionState)Volatile.Read(ref _state);

    /// <summary>
    /// Opens a session, waits for Google to accept it, then closes it.
    /// Returns null when the key works for live voice, otherwise why it doesn't.
    /// </summary>
    public static async Task<CloseInfo?> TestAsync(string apiKey, string? model, TimeSpan? timeout = null)
    {
        var result = new TaskCompletionSource<CloseInfo?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new LiveSession(apiKey, model);
        session.Ready += _ => result.TrySetResult(null);
        session.Closed += (_, info) => result.TrySetResult(info);
        session.Start();
        var finished = await Task.WhenAny(result.Task, Task.Delay(timeout ?? TimeSpan.FromSeconds(10))).ConfigureAwait(false);
        session.Close("key check");
        return finished == result.Task
            ? await result.Task.ConfigureAwait(false)
            : new CloseInfo(false, CloseKind.Network, "Google didn't answer in time. Check your internet connection.");
    }

    public event Action<ILiveSession>? Ready;
    public event Action<ILiveSession>? GoingAway;
    public event Action<ILiveSession, LiveMessage>? Message;
    public event Action<ILiveSession, CloseInfo>? Closed;

    public void Start() => _ = Task.Run(RunAsync);

    public bool TrySendAudio(byte[] pcm16k) =>
        State == LiveSessionState.Ready && _outgoing.Writer.TryWrite(LiveProtocol.BuildAudioMessage(pcm16k));

    public void BeginDrain() =>
        Interlocked.CompareExchange(ref _state, (int)LiveSessionState.Draining, (int)LiveSessionState.Ready);

    public void Close(string why)
    {
        if (Interlocked.Exchange(ref _closedByUs, 1) == 1) return;
        Volatile.Write(ref _state, (int)LiveSessionState.Closed);
        _outgoing.Writer.TryComplete();
        _ = Task.Run(async () =>
        {
            try
            {
                if (_socket.State == WebSocketState.Open)
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, why, timeout.Token).ConfigureAwait(false);
                }
            }
            catch (Exception) { /* closing anyway */ }
            finally
            {
                _cts.Cancel();
                _socket.Dispose();
            }
        });
    }

    private async Task RunAsync()
    {
        CloseInfo? info = null;
        try
        {
            await _socket.ConnectAsync(_uri, _cts.Token).ConfigureAwait(false);
            await SendTextAsync(_setupJson).ConfigureAwait(false);
            _ = Task.Run(SendLoopAsync);
            info = await ReceiveLoopAsync().ConfigureAwait(false);
        }
        catch (Exception) when (_closedByUs == 1)
        {
            return;
        }
        catch (WebSocketException)
        {
            info = new CloseInfo(false, CloseKind.Network, "Couldn't reach Gemini. Check your internet connection.");
        }
        catch (Exception)
        {
            info = new CloseInfo(false, CloseKind.Network, "");
        }

        if (Interlocked.Exchange(ref _state, (int)LiveSessionState.Closed) == (int)LiveSessionState.Closed) return;
        if (_closedByUs == 1) return;
        _outgoing.Writer.TryComplete();
        _cts.Cancel();
        Closed?.Invoke(this, info ?? new CloseInfo(false, CloseKind.Network, ""));
    }

    private async Task<CloseInfo> ReceiveLoopAsync()
    {
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        while (true)
        {
            var result = await _socket.ReceiveAsync(buffer, _cts.Token).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
                return LiveProtocol.ExplainKeyRejection(
                    LiveProtocol.ClassifyClose((int?)_socket.CloseStatus, _socket.CloseStatusDescription), _apiKey);

            message.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage) continue;

            var text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            message.SetLength(0);
            Dispatch(LiveProtocol.Parse(text));
        }
    }

    private void Dispatch(LiveMessage? msg)
    {
        if (msg is null || State == LiveSessionState.Closed) return;

        if (msg.SetupComplete)
        {
            if (Interlocked.CompareExchange(ref _state, (int)LiveSessionState.Ready, (int)LiveSessionState.Connecting)
                == (int)LiveSessionState.Connecting)
                Ready?.Invoke(this);
            return;
        }
        if (msg.GoAway)
        {
            GoingAway?.Invoke(this);
            return;
        }
        if (msg.HasContent) Message?.Invoke(this, msg);
    }

    private async Task SendLoopAsync()
    {
        try
        {
            await foreach (var text in _outgoing.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
                await SendTextAsync(text).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The receive loop reports why the connection ended.
        }
    }

    private Task SendTextAsync(string text) =>
        _socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, _cts.Token);
}
