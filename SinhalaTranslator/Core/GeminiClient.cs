using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SinhalaTranslator.Core;

/// <summary>
/// Talks to the Gemini REST API directly with the user's own API key.
/// Nothing in this class depends on Windows, so it is unit-tested on any OS.
/// </summary>
public sealed class GeminiClient
{
    public const string BaseUrl = "https://generativelanguage.googleapis.com/v1beta/";

    /// <summary>Models tried in this order when the user has not picked one.</summary>
    public static readonly string[] PreferredModels =
    {
        "gemini-3.5-flash-lite",
        "gemini-3.8-flash",
        "gemini-3.6-flash",
        "gemini-3.1-flash-lite",
        "gemini-2.5-flash",
    };

    public const string SystemInstruction = Prompts.Translate;

    private readonly HttpClient _http;

    public GeminiClient(HttpClient http) => _http = http;

    // ---------------------------------------------------------------- models / key test

    /// <summary>
    /// Lists the models this key can call with generateContent. Used as the free "test key" call.
    /// Throws <see cref="GeminiException"/> when the key is invalid or the network is down.
    /// </summary>
    public async Task<IReadOnlyList<string>> ListModelsAsync(string apiKey, CancellationToken ct = default)
    {
        var models = new List<string>();
        string? pageToken = null;
        do
        {
            var url = BaseUrl + "models?pageSize=200" +
                      (pageToken is null ? "" : "&pageToken=" + Uri.EscapeDataString(pageToken));
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("x-goog-api-key", apiKey);

            using var response = await SendAsync(request, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw GeminiErrors.FromHttp((int)response.StatusCode, body);

            var (page, next) = ParseModelList(body);
            models.AddRange(page);
            pageToken = next;
        } while (!string.IsNullOrEmpty(pageToken));

        return models;
    }

    public static (List<string> Models, string? NextPageToken) ParseModelList(string json)
    {
        var result = new List<string>();
        var root = JsonNode.Parse(json);
        if (root?["models"] is JsonArray array)
        {
            foreach (var model in array)
            {
                var name = (string?)model?["name"];
                if (string.IsNullOrEmpty(name)) continue;

                var methods = model?["supportedGenerationMethods"] as JsonArray;
                var canGenerate = methods is null || methods.Any(m => (string?)m == "generateContent");
                if (!canGenerate) continue;

                result.Add(name.StartsWith("models/", StringComparison.Ordinal) ? name["models/".Length..] : name);
            }
        }
        return (result, (string?)root?["nextPageToken"]);
    }

    /// <summary>
    /// Picks the model to use: the saved one if the key can still use it, otherwise the first
    /// preferred model the key can use, otherwise any Flash model, otherwise the saved/default name.
    /// </summary>
    public static string ChooseModel(IReadOnlyCollection<string> available, string? saved)
    {
        if (!string.IsNullOrWhiteSpace(saved) && available.Contains(saved)) return saved;
        foreach (var preferred in PreferredModels)
            if (available.Contains(preferred)) return preferred;
        var anyFlash = available.FirstOrDefault(m => m.Contains("flash", StringComparison.OrdinalIgnoreCase)
                                                     && !m.Contains("image", StringComparison.OrdinalIgnoreCase)
                                                     && !m.Contains("tts", StringComparison.OrdinalIgnoreCase)
                                                     && !m.Contains("audio", StringComparison.OrdinalIgnoreCase));
        return anyFlash ?? (string.IsNullOrWhiteSpace(saved) ? PreferredModels[0] : saved);
    }

    /// <summary>Text models worth showing in the settings drop-down, preferred ones first.</summary>
    public static List<string> SuggestedModels(IEnumerable<string> available)
    {
        var textModels = available
            .Where(m => m.StartsWith("gemini", StringComparison.OrdinalIgnoreCase))
            .Where(m => !m.Contains("image", StringComparison.OrdinalIgnoreCase)
                        && !m.Contains("tts", StringComparison.OrdinalIgnoreCase)
                        && !m.Contains("audio", StringComparison.OrdinalIgnoreCase)
                        && !m.Contains("live", StringComparison.OrdinalIgnoreCase)
                        && !m.Contains("embedding", StringComparison.OrdinalIgnoreCase))
            .Distinct()
            .ToList();

        return textModels
            .OrderBy(m => Array.IndexOf(PreferredModels, m) is var i && i >= 0 ? i : int.MaxValue)
            .ThenBy(m => m.Contains("flash", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenByDescending(m => m, StringComparer.Ordinal)
            .ToList();
    }

    // ---------------------------------------------------------------- translation

    /// <summary>
    /// Streams the Sinhala translation piece by piece as Gemini produces it.
    /// </summary>
    public async IAsyncEnumerable<string> StreamTranslationAsync(
        string apiKey, string model, string englishText,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var piece in StreamAsync(apiKey, model, englishText, TranslationMode.Translate, ct).ConfigureAwait(false))
            yield return piece;
    }

    /// <summary>
    /// Streams Gemini's reply for the given mode (translation, dictionary entry or simple explanation).
    /// </summary>
    public async IAsyncEnumerable<string> StreamAsync(
        string apiKey, string model, string englishText, TranslationMode mode,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var response = await OpenStreamAsync(apiKey, model, englishText, mode, ct).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var parser = new SseChunkParser();
        while (true)
        {
            var line = await ReadLineAsync(reader, ct).ConfigureAwait(false);
            if (line is null) break;
            foreach (var piece in parser.Feed(line))
                yield return piece;
        }

        foreach (var piece in parser.Complete())
            yield return piece;
    }

    private static async Task<string?> ReadLineAsync(StreamReader reader, CancellationToken ct)
    {
        try
        {
            return await reader.ReadLineAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException && !ct.IsCancellationRequested)
        {
            throw new GeminiException(GeminiErrorKind.Network, "The connection to Gemini was interrupted.", inner: ex);
        }
    }

    private async Task<HttpResponseMessage> OpenStreamAsync(string apiKey, string model, string text, TranslationMode mode, CancellationToken ct)
    {
        var response = await PostStreamAsync(apiKey, model, text, mode, tuneForSpeed: true, ct).ConfigureAwait(false);
        if (response.IsSuccessStatusCode) return response;

        var status = (int)response.StatusCode;
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        response.Dispose();

        // A model that rejects our speed settings (thinking level / temperature) gets one plain retry.
        if (status == (int)HttpStatusCode.BadRequest && GeminiErrors.MentionsGenerationConfig(body))
        {
            response = await PostStreamAsync(apiKey, model, text, mode, tuneForSpeed: false, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return response;

            status = (int)response.StatusCode;
            body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            response.Dispose();
        }

        throw GeminiErrors.FromHttp(status, body);
    }

    private async Task<HttpResponseMessage> PostStreamAsync(string apiKey, string model, string text, TranslationMode mode, bool tuneForSpeed, CancellationToken ct)
    {
        var url = $"{BaseUrl}models/{Uri.EscapeDataString(model)}:streamGenerateContent?alt=sse";
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(BuildRequestBody(model, text, tuneForSpeed, mode), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("x-goog-api-key", apiKey);
        return await SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, HttpCompletionOption option, CancellationToken ct)
    {
        try
        {
            return await _http.SendAsync(request, option, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new GeminiException(GeminiErrorKind.Network, "Couldn't reach Gemini.", inner: ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new GeminiException(GeminiErrorKind.Network, "Gemini took too long to respond.", inner: ex);
        }
    }

    public static string BuildRequestBody(string model, string englishText, bool tuneForSpeed = true,
        TranslationMode mode = TranslationMode.Translate)
    {
        var generationConfig = new JsonObject();
        if (tuneForSpeed)
        {
            // Gemini 3 models are tuned for the default temperature; only older models get a low one.
            if (model.StartsWith("gemini-2", StringComparison.OrdinalIgnoreCase))
                generationConfig["temperature"] = 0.2;

            var thinking = ThinkingConfigFor(model);
            if (thinking is not null) generationConfig["thinkingConfig"] = thinking;
        }

        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject
            {
                ["parts"] = new JsonArray(new JsonObject { ["text"] = Prompts.For(mode) }),
            },
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = englishText }),
            }),
        };
        if (generationConfig.Count > 0) body["generationConfig"] = generationConfig;
        return body.ToJsonString();
    }

    /// <summary>
    /// Translation needs little reasoning, so keep thinking as low as each model allows (faster, cheaper).
    /// Returns null to leave the model's default.
    /// </summary>
    public static JsonObject? ThinkingConfigFor(string model)
    {
        var m = model.ToLowerInvariant();
        if (m.StartsWith("gemini-2.5-flash")) return new JsonObject { ["thinkingBudget"] = 0 };
        if (m.Contains("flash-lite")) return null;                       // Gemini 3 Flash-Lite already defaults to minimal
        if (m.StartsWith("gemini-3.8-flash")) return new JsonObject { ["thinkingLevel"] = "LOW" };
        if (m.StartsWith("gemini-3.6-flash") || m.StartsWith("gemini-3-flash"))
            return new JsonObject { ["thinkingLevel"] = "MINIMAL" };
        if (m.StartsWith("gemini-3") && m.Contains("flash")) return new JsonObject { ["thinkingLevel"] = "LOW" };
        return null;
    }
}

/// <summary>
/// Turns the server-sent events from streamGenerateContent into text pieces.
/// Each event is "data: {GenerateContentResponse JSON}" followed by a blank line.
/// </summary>
public sealed class SseChunkParser
{
    private readonly StringBuilder _data = new();
    private string? _blockReason;

    public bool HasText { get; private set; }

    public IEnumerable<string> Feed(string line)
    {
        if (line.Length == 0)
            return Flush();

        if (line.StartsWith("data:", StringComparison.Ordinal))
        {
            var value = line.Length > 5 && line[5] == ' ' ? line[6..] : line[5..];
            if (_data.Length > 0) _data.Append('\n');
            _data.Append(value);
        }
        // Comment lines (":"), "event:" and "id:" lines are not used by Gemini and are ignored.
        return Array.Empty<string>();
    }

    /// <summary>Call when the stream ends. Throws if Gemini returned no translation.</summary>
    public IEnumerable<string> Complete()
    {
        var rest = Flush();
        if (!HasText && rest.Count == 0)
        {
            if (_blockReason is not null)
                throw new GeminiException(GeminiErrorKind.Blocked,
                    $"Gemini declined to translate this text ({_blockReason}).");
            throw new GeminiException(GeminiErrorKind.Other, "Gemini returned an empty response.");
        }
        return rest;
    }

    private List<string> Flush()
    {
        var pieces = new List<string>();
        if (_data.Length == 0) return pieces;

        var json = _data.ToString().Trim();
        _data.Clear();
        if (json.Length == 0 || json == "[DONE]") return pieces;

        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (JsonException) { return pieces; }   // a malformed keep-alive is harmless

        if (root?["error"] is JsonObject)
            throw GeminiErrors.FromHttp((int?)root["error"]?["code"] ?? 500, json);

        var blockReason = (string?)root?["promptFeedback"]?["blockReason"];
        if (!string.IsNullOrEmpty(blockReason)) _blockReason = blockReason;

        if (root?["candidates"] is JsonArray candidates && candidates.Count > 0)
        {
            var candidate = candidates[0];
            if (candidate?["content"]?["parts"] is JsonArray parts)
            {
                foreach (var part in parts)
                {
                    if (part?["thought"] is JsonValue thought && thought.TryGetValue(out bool isThought) && isThought)
                        continue;
                    var text = (string?)part?["text"];
                    if (string.IsNullOrEmpty(text)) continue;
                    HasText = true;
                    pieces.Add(text);
                }
            }

            var finish = (string?)candidate?["finishReason"];
            if (finish is "SAFETY" or "PROHIBITED_CONTENT" or "BLOCKLIST" or "RECITATION" or "SPII")
                _blockReason ??= finish;
        }
        return pieces;
    }
}
