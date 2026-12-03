namespace SinhalaTranslator.Core.Voice;

public enum LagState { Ok, Behind, Far }

/// <summary>
/// Says whether the Sinhala voice is falling behind. It looks at the smallest amount of queued speech
/// over the last few seconds: if the queue never empties for that long, translation really is behind.
/// </summary>
public sealed class LagMeter
{
    public const double WindowSeconds = 5;
    public const double BehindSeconds = 1.5;
    public const double FarSeconds = 4;

    private readonly Queue<(double Time, double Backlog)> _samples = new();

    public double Lag { get; private set; }

    public LagState State => Lag < BehindSeconds ? LagState.Ok : Lag < FarSeconds ? LagState.Behind : LagState.Far;

    public void Add(double nowSeconds, double backlogSeconds)
    {
        _samples.Enqueue((nowSeconds, Math.Max(0, backlogSeconds)));
        while (_samples.Count > 0 && nowSeconds - _samples.Peek().Time > WindowSeconds) _samples.Dequeue();
        Lag = _samples.Min(s => s.Backlog);
    }

    public void Reset()
    {
        _samples.Clear();
        Lag = 0;
    }

    /// <summary>The lag in seconds, rounded to the nearest half second.</summary>
    public string RoundedSeconds => (Math.Round(Lag * 2) / 2).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
}
