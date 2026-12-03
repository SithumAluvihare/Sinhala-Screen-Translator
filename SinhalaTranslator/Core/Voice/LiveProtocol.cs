using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SinhalaTranslator.Core.Voice;

/// <summary>A piece of translated speech: 16-bit little-endian mono PCM.</summary>
public sealed record AudioChunk(byte[] Pcm, int SampleRate);

/// <summary>One message from the Gemini Live API, reduced to what the app uses.</summary>
public sealed class LiveMessage
{
    public bool SetupComplete { get; init; }
    public bool GoAway { get; init; }
    public bool Interrupted { get; init; }
    public bool TurnComplete { get; init; }
    public string? InputText { get; init; }
    public string? OutputText { get; init; }
    public IReadOnlyList<AudioChunk> Audio { get; init; } = Array.Empty<AudioChunk>();

    public bool HasContent => Interrupted || TurnComplete || InputText is not null || OutputText is not null || Audio.Count > 0;
}

public enum CloseKind { Network, Key, Model, Quota, Other }

/// <summary>Why a Live session ended, in words a student can act on.</summary>
public sealed record CloseInfo(bool Fatal, CloseKind Kind, string Message);

/// <summary>
/// The Gemini Live API messages used for speech translation. Pure functions, so they are tested on any OS.
/// </summary>
public static class LiveProtocol
{
    public const string DefaultModel = "gemini-3.5-live-translate-preview";
    public const string DefaultTarget = "si";
    public const int InputSampleRate = 16000;
    public const int DefaultOutputSampleRate = 24000;

    private const string SocketUrl =
        "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent";

    public static Uri BuildUri(string apiKey) => new(SocketUrl + "?key=" + Uri.EscapeDataString(apiKey));

    public static string NormalizeModel(string? model)
    {
        var m = (model ?? "").Trim();
        if (m.StartsWith("models/", StringComparison.Ordinal)) m = m["models/".Length..];
        return m.Length == 0 ? DefaultModel : m;
    }

    public static string BuildSetup(string? model, string? targetLanguage = DefaultTarget)
    {
        var target = string.IsNullOrWhiteSpace(targetLanguage) ? DefaultTarget : targetLanguage.Trim();
        var setup = new JsonObject
        {
            ["setup"] = new JsonObject
            {
                ["model"] = "models/" + NormalizeModel(model),
                ["inputAudioTranscription"] = new JsonObject(),
                ["outputAudioTranscription"] = new JsonObject(),
                ["generationConfig"] = new JsonObject
                {
                    ["responseModalities"] = new JsonArray("AUDIO"),
                    ["translationConfig"] = new JsonObject
                    {
                        ["targetLanguageCode"] = target,
                        // false: stay silent when someone already speaks the target language.
                        ["echoTargetLanguage"] = false,
                    },
                },
            },
        };
        return setup.ToJsonString();
    }

    /// <summary>A 100 ms chunk of 16 kHz 16-bit mono microphone or computer audio.</summary>
    public static string BuildAudioMessage(ReadOnlySpan<byte> pcm16k)
    {
        // Written by hand: this runs ten times a second, and the Base64 needs no escaping.
        var b64 = Convert.ToBase64String(pcm16k);
        return new StringBuilder(b64.Length + 96)
            .Append("{\"realtimeInput\":{\"audio\":{\"data\":\"").Append(b64)
            .Append("\",\"mimeType\":\"audio/pcm;rate=16000\"}}}")
            .ToString();
    }

    /// <summary>Returns null for anything that isn't a JSON object.</summary>
    public static LiveMessage? Parse(string json)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (System.Text.Json.JsonException) { return null; }
        if (root is not JsonObject obj) return null;

        if (obj["setupComplete"] is not null) return new LiveMessage { SetupComplete = true };
        if (obj["goAway"] is not null) return new LiveMessage { GoAway = true };
        if (obj["serverContent"] is not JsonObject sc) return new LiveMessage();

        var audio = new List<AudioChunk>();
        if (sc["modelTurn"]?["parts"] is JsonArray parts)
        {
            foreach (var part in parts)
            {
                var data = (string?)part?["inlineData"]?["data"];
                if (string.IsNullOrEmpty(data)) continue;
                byte[] pcm;
                try { pcm = Convert.FromBase64String(data); }
                catch (FormatException) { continue; }
                if (pcm.Length >= 2)
                    audio.Add(new AudioChunk(pcm, SampleRateOf((string?)part?["inlineData"]?["mimeType"])));
            }
        }

        return new LiveMessage
        {
            Interrupted = IsTrue(sc["interrupted"]),
            TurnComplete = IsTrue(sc["turnComplete"]),
            InputText = NonEmpty((string?)sc["inputTranscription"]?["text"]),
            OutputText = NonEmpty((string?)sc["outputTranscription"]?["text"]),
            Audio = audio,
        };
    }

    public static int SampleRateOf(string? mimeType)
    {
        var match = Regex.Match(mimeType ?? "", @"rate=(\d+)");
        return match.Success && int.TryParse(match.Groups[1].Value, out var rate) && rate is >= 8000 and <= 96000
            ? rate
            : DefaultOutputSampleRate;
    }

    /// <summary>Turns a WebSocket close into a message, and says whether retrying could help.</summary>
    public static CloseInfo ClassifyClose(int? code, string? reason)
    {
        var r = (reason ?? "").Trim();
        if (Regex.IsMatch(r, @"api.?key|unauthenticated|credential|permission denied", RegexOptions.IgnoreCase))
            return new CloseInfo(true, CloseKind.Key, "Google rejected your API key. Check it in Settings, or create a new one in Google AI Studio.");
        if (Regex.IsMatch(r, @"not found|not supported|unsupported|model", RegexOptions.IgnoreCase))
            return new CloseInfo(true, CloseKind.Model, $"The voice model isn't available ({r}). Check the voice model in Settings.");
        if (Regex.IsMatch(r, @"quota|exhausted|rate.?limit", RegexOptions.IgnoreCase))
            return new CloseInfo(true, CloseKind.Quota, "Your Gemini quota is used up for now. Try again later, or check your limits in Google AI Studio.");
        if (Regex.IsMatch(r, "billing", RegexOptions.IgnoreCase) || code is 1007 or 1008)
            return new CloseInfo(true, CloseKind.Other, r.Length > 0 ? $"Google refused the connection: {r}" : $"Google refused the connection (code {code}).");
        return new CloseInfo(false, CloseKind.Network, r.Length > 0 ? $"Connection closed: {r}" : "");
    }

    /// <summary>
    /// Google's newer keys (starting "AQ.") work for text but are refused by the live audio connection.
    /// When Google rejects one of those, say so plainly instead of calling the key invalid.
    /// </summary>
    public static CloseInfo ExplainKeyRejection(CloseInfo info, string apiKey) =>
        info.Kind == CloseKind.Key && apiKey.StartsWith("AQ.", StringComparison.Ordinal)
            ? info with
            {
                Message = "Your key works for screen translation, but Google doesn't accept this newer type of key " +
                          "(starting \"AQ.\") for live voice yet. Add a key that starts with \"AIza\" in Settings > Voice key.",
            }
            : info;

    private static bool IsTrue(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue(out bool b) && b;

    private static string? NonEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;
}
