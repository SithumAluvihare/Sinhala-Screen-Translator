using System.Text;

namespace SinhalaTranslator.Core.Voice;

/// <summary>One stretch of speech: what was heard in English and the Sinhala that came back.</summary>
public sealed class TranscriptTurn
{
    internal readonly StringBuilder EnglishText = new();
    internal readonly StringBuilder SinhalaText = new();

    public string English => EnglishText.ToString();
    public string Sinhala => SinhalaText.ToString();

    /// <summary>True while words may still be added to this turn.</summary>
    public bool IsLive { get; internal set; } = true;
}

/// <summary>
/// The live transcript. A turn closes when Gemini says it's complete, or after a few seconds of quiet.
/// </summary>
public sealed class Transcript
{
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(3.5);

    private readonly List<TranscriptTurn> _turns = new();
    private DateTime _lastActivity;

    public IReadOnlyList<TranscriptTurn> Turns => _turns;

    public TranscriptTurn? Current => _turns.Count > 0 && _turns[^1].IsLive ? _turns[^1] : null;

    /// <summary>Returns the turn that changed, so the screen can redraw just that one.</summary>
    public TranscriptTurn AppendEnglish(string text, DateTime now) => Append(text, now, english: true);

    public TranscriptTurn AppendSinhala(string text, DateTime now) => Append(text, now, english: false);

    private TranscriptTurn Append(string text, DateTime now, bool english)
    {
        var turn = Current ?? NewTurn();
        (english ? turn.EnglishText : turn.SinhalaText).Append(text);
        _lastActivity = now;
        return turn;
    }

    private TranscriptTurn NewTurn()
    {
        var turn = new TranscriptTurn();
        _turns.Add(turn);
        return turn;
    }

    /// <summary>Closes the current turn after a quiet spell. Returns true if something changed.</summary>
    public bool Tick(DateTime now) => Current is not null && now - _lastActivity >= IdleTimeout && Finish();

    /// <summary>Closes the current turn: trims it, and drops it if it's empty. Returns true if there was one.</summary>
    public bool Finish()
    {
        var turn = Current;
        if (turn is null) return false;

        Trim(turn.EnglishText);
        Trim(turn.SinhalaText);
        turn.IsLive = false;
        if (turn.EnglishText.Length == 0 && turn.SinhalaText.Length == 0) _turns.RemoveAt(_turns.Count - 1);
        return true;
    }

    public void Clear() => _turns.Clear();

    /// <summary>English and Sinhala of every turn, with a blank line between turns.</summary>
    public string ToText() => string.Join(Environment.NewLine + Environment.NewLine,
        _turns.Select(t => string.Join(Environment.NewLine,
                new[] { t.English.Trim(), t.Sinhala.Trim() }.Where(s => s.Length > 0)))
            .Where(s => s.Length > 0));

    private static void Trim(StringBuilder sb)
    {
        var s = sb.ToString().Trim();
        sb.Clear().Append(s);
    }
}
