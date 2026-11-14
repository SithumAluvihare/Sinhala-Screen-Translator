using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using SinhalaTranslator.Core;

var tests = new List<(string Name, Func<Task> Run)>
{
    ("request body: flash-lite keeps model defaults", () =>
    {
        var body = JsonNode.Parse(GeminiClient.BuildRequestBody("gemini-3.5-flash-lite", "Hello"))!;
        Check.Equal("Hello", (string?)body["contents"]![0]!["parts"]![0]!["text"]);
        Check.Equal("user", (string?)body["contents"]![0]!["role"]);
        Check.True(((string?)body["systemInstruction"]!["parts"]![0]!["text"])!.Contains("Sinhala"), "system instruction");
        Check.True(body["generationConfig"] is null, "no generationConfig for flash-lite");
        return Task.CompletedTask;
    }),
    ("request body: 3.8 flash uses LOW thinking, no temperature", () =>
    {
        var body = JsonNode.Parse(GeminiClient.BuildRequestBody("gemini-3.8-flash", "x"))!;
        Check.Equal("LOW", (string?)body["generationConfig"]!["thinkingConfig"]!["thinkingLevel"]);
        Check.True(body["generationConfig"]!["temperature"] is null, "no temperature for Gemini 3");
        return Task.CompletedTask;
    }),
    ("request body: 2.5 flash disables thinking and lowers temperature", () =>
    {
        var body = JsonNode.Parse(GeminiClient.BuildRequestBody("gemini-2.5-flash", "x"))!;
        Check.Equal(0, (int?)body["generationConfig"]!["thinkingConfig"]!["thinkingBudget"]);
        Check.Equal(0.2, (double?)body["generationConfig"]!["temperature"]);
        var plain = JsonNode.Parse(GeminiClient.BuildRequestBody("gemini-2.5-flash", "x", tuneForSpeed: false))!;
        Check.True(plain["generationConfig"] is null, "plain retry has no generationConfig");
        return Task.CompletedTask;
    }),
    ("modes: single words get a dictionary entry, sentences are translated", () =>
    {
        Check.Equal(TranslationMode.WordLookup, Prompts.ModeFor("  photosynthesis "));
        Check.Equal(TranslationMode.WordLookup, Prompts.ModeFor("PID controller"));
        Check.Equal(TranslationMode.WordLookup, Prompts.ModeFor("rate of change"));
        Check.Equal(TranslationMode.Translate, Prompts.ModeFor("The rate of change"));
        Check.Equal(TranslationMode.Translate, Prompts.ModeFor("It works."));
        Check.Equal(TranslationMode.Translate, Prompts.ModeFor("V = IR"));
        Check.Equal(TranslationMode.Translate, Prompts.ModeFor("42"));
        Check.Equal(TranslationMode.Translate, Prompts.ModeFor("Figure 3"));
        Check.Equal(TranslationMode.Translate, Prompts.ModeFor(""));
        Check.Equal(TranslationMode.Translate, Prompts.ModeFor("pneumonoultramicroscopicsilicovolcanoconiosis"));
        return Task.CompletedTask;
    }),
    ("request body: each mode sends its own instruction", () =>
    {
        string Instruction(TranslationMode mode) => (string)JsonNode.Parse(
            GeminiClient.BuildRequestBody("gemini-3.5-flash-lite", "x", mode: mode))!["systemInstruction"]!["parts"]![0]!["text"]!;
        Check.Equal(Prompts.Translate, Instruction(TranslationMode.Translate));
        Check.Equal(Prompts.WordLookup, Instruction(TranslationMode.WordLookup));
        Check.Equal(Prompts.Explain, Instruction(TranslationMode.Explain));
        Check.True(Prompts.WordLookup != Prompts.Explain && Prompts.Explain != Prompts.Translate, "instructions differ");
        return Task.CompletedTask;
    }),
    ("SSE parser: joins text, skips thoughts and blank keep-alives", () =>
    {
        var parser = new SseChunkParser();
        var pieces = new List<string>();
        foreach (var line in Sse(
                     """{"candidates":[{"content":{"parts":[{"text":"thinking...","thought":true},{"text":"PID "}]}}]}""",
                     """{"candidates":[{"content":{"parts":[{"text":"පාලකය"}]}}]}""",
                     """{"candidates":[{"content":{"parts":[{"text":"."}]},"finishReason":"STOP"}],"usageMetadata":{}}"""))
            pieces.AddRange(parser.Feed(line));
        pieces.AddRange(parser.Complete());
        Check.Equal("PID පාලකය.", string.Concat(pieces));
        return Task.CompletedTask;
    }),
    ("SSE parser: event without trailing blank line is flushed at the end", () =>
    {
        var parser = new SseChunkParser();
        var pieces = parser.Feed("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"අවසන්\"}]}}]}").ToList();
        pieces.AddRange(parser.Complete());
        Check.Equal("අවසන්", string.Concat(pieces));
        return Task.CompletedTask;
    }),
    ("SSE parser: blocked prompt raises Blocked", () =>
    {
        var parser = new SseChunkParser();
        foreach (var line in Sse("""{"promptFeedback":{"blockReason":"SAFETY"}}""")) parser.Feed(line).ToList();
        var ex = Check.Throws<GeminiException>(() => parser.Complete().ToList());
        Check.Equal(GeminiErrorKind.Blocked, ex.Kind);
        Check.True(ex.Message.Contains("SAFETY"), "reason in message");
        return Task.CompletedTask;
    }),
    ("SSE parser: empty stream raises Other", () =>
    {
        var parser = new SseChunkParser();
        var ex = Check.Throws<GeminiException>(() => parser.Complete().ToList());
        Check.Equal(GeminiErrorKind.Other, ex.Kind);
        return Task.CompletedTask;
    }),
    ("SSE parser: error object inside the stream raises", () =>
    {
        var parser = new SseChunkParser();
        var ex = Check.Throws<GeminiException>(() =>
        {
            foreach (var line in Sse("""{"error":{"code":429,"message":"Resource exhausted","status":"RESOURCE_EXHAUSTED"}}""")) parser.Feed(line).ToList();
        });
        Check.Equal(GeminiErrorKind.RateLimited, ex.Kind);
        return Task.CompletedTask;
    }),
    ("errors: HTTP responses map to the right kind", () =>
    {
        Check.Equal(GeminiErrorKind.InvalidKey, GeminiErrors.FromHttp(400,
            """{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT"}}""").Kind);
        Check.Equal(GeminiErrorKind.RateLimited, GeminiErrors.FromHttp(429, """{"error":{"code":429,"message":"Quota exceeded","status":"RESOURCE_EXHAUSTED"}}""").Kind);
        Check.Equal(GeminiErrorKind.ModelNotFound, GeminiErrors.FromHttp(404, """{"error":{"code":404,"message":"models/x is not found","status":"NOT_FOUND"}}""").Kind);
        Check.Equal(GeminiErrorKind.RegionNotSupported, GeminiErrors.FromHttp(400, """{"error":{"code":400,"message":"User location is not supported for the API use.","status":"FAILED_PRECONDITION"}}""").Kind);
        Check.Equal(GeminiErrorKind.InvalidKey, GeminiErrors.FromHttp(403, """{"error":{"code":403,"message":"Permission denied","status":"PERMISSION_DENIED"}}""").Kind);
        Check.Equal(GeminiErrorKind.ServerError, GeminiErrors.FromHttp(503, "<html>Service Unavailable</html>").Kind);
        Check.Equal(GeminiErrorKind.Other, GeminiErrors.FromHttp(400, """{"error":{"code":400,"message":"Bad thing","status":"INVALID_ARGUMENT"}}""").Kind);
        return Task.CompletedTask;
    }),
    ("errors: user messages offer Settings only when it helps", () =>
    {
        Check.True(GeminiErrors.Describe(new GeminiException(GeminiErrorKind.InvalidKey, "x")).OfferSettings, "invalid key -> settings");
        Check.True(GeminiErrors.Describe(new GeminiException(GeminiErrorKind.ModelNotFound, "x")).OfferSettings, "model -> settings");
        Check.True(!GeminiErrors.Describe(new GeminiException(GeminiErrorKind.RateLimited, "x")).OfferSettings, "rate limit -> no settings");
        Check.Equal("No connection", GeminiErrors.Describe(new HttpRequestException("down")).Title);
        return Task.CompletedTask;
    }),
    ("models: list parsing, choice and suggestions", () =>
    {
        var (models, next) = GeminiClient.ParseModelList("""
            {"models":[
              {"name":"models/gemini-3.8-flash","supportedGenerationMethods":["generateContent","countTokens"]},
              {"name":"models/gemini-3.5-flash-lite","supportedGenerationMethods":["generateContent"]},
              {"name":"models/gemini-embedding-001","supportedGenerationMethods":["embedContent"]},
              {"name":"models/gemini-3.8-flash-image","supportedGenerationMethods":["generateContent"]},
              {"name":"models/gemini-3.1-pro","supportedGenerationMethods":["generateContent"]}
            ],"nextPageToken":"abc"}
            """);
        Check.Equal("abc", next);
        Check.True(!models.Contains("gemini-embedding-001"), "embedding filtered (no generateContent)");
        Check.Equal("gemini-3.5-flash-lite", GeminiClient.ChooseModel(models, null));
        Check.Equal("gemini-3.8-flash", GeminiClient.ChooseModel(models, "gemini-3.8-flash"));
        Check.Equal("gemini-3.5-flash-lite", GeminiClient.ChooseModel(models, "gemini-retired-model"));
        Check.Equal("gemini-9-flash", GeminiClient.ChooseModel(new[] { "gemini-9-flash-image", "gemini-9-flash" }, null));
        var suggested = GeminiClient.SuggestedModels(models);
        Check.Equal("gemini-3.5-flash-lite", suggested[0]);
        Check.Equal("gemini-3.8-flash", suggested[1]);
        Check.True(!suggested.Contains("gemini-3.8-flash-image"), "image model hidden");
        Check.True(suggested.Contains("gemini-3.1-pro"), "pro model still offered");
        return Task.CompletedTask;
    }),
    ("OCR joiner: lines flow into paragraphs, hyphenation rejoined", () =>
    {
        var text = OcrTextJoiner.Join(new[]
        {
            new RecognizedLine("A PID controller continuously", 0, 20),
            new RecognizedLine("calculates an error value. The control-", 24, 20),
            new RecognizedLine("ler then applies a correction.", 48, 20),
            new RecognizedLine("   ", 72, 20),
            new RecognizedLine("Each term has a distinct role.", 100, 20),
            new RecognizedLine("Self-tuning is - covered later.", 124, 20),
        });
        Check.Equal("A PID controller continuously calculates an error value. The controller then applies a correction.\n\n" +
                    "Each term has a distinct role. Self-tuning is - covered later.", text);
        Check.Equal("", OcrTextJoiner.Join(Array.Empty<RecognizedLine>()));
        Check.Equal("Vdd-", OcrTextJoiner.Join(new[] { new RecognizedLine("Vdd-", 0, 20) }));
        Check.Equal("Vdd- GND", OcrTextJoiner.Join(new[] { new RecognizedLine("Vdd-", 0, 20), new RecognizedLine("GND", 22, 20) }));
        return Task.CompletedTask;
    }),
    ("placement: right, left, below, above, overlap", () =>
    {
        var work = new PixelRect(0, 0, 1920, 1040);
        Check.Equal((612, 300), PanelPlacement.Place(new PixelRect(100, 300, 500, 100), work, 400, 500, 12));
        Check.Equal((1088, 300), PanelPlacement.Place(new PixelRect(1500, 300, 400, 100), work, 400, 500, 12));
        Check.Equal((612, 540), PanelPlacement.Place(new PixelRect(100, 900, 500, 100), work, 400, 500, 12));          // moved up to fit
        Check.Equal((100, 312), PanelPlacement.Place(new PixelRect(100, 100, 1700, 200), work, 400, 500, 12));        // below
        Check.Equal((100, 288), PanelPlacement.Place(new PixelRect(100, 800, 1700, 200), work, 400, 500, 12));        // above
        Check.Equal((1520, 0), PanelPlacement.Place(new PixelRect(0, 0, 1920, 1040), work, 400, 500, 12));            // overlap
        var secondMonitor = new PixelRect(1920, 0, 1280, 1000);
        Check.Equal((2632, 50), PanelPlacement.Place(new PixelRect(2000, 50, 620, 300), secondMonitor, 400, 500, 12));
        return Task.CompletedTask;
    }),
    ("cache: keeps the most recent entries, whitespace-insensitive keys", () =>
    {
        var cache = new TranslationCache(2);
        cache.Add(TranslationCache.MakeKey("m", "one  two\nthree"), "1");
        cache.Add(TranslationCache.MakeKey("m", "b"), "2");
        Check.True(cache.TryGet(TranslationCache.MakeKey("m", "one two three"), out var v) && v == "1", "hit after whitespace change");
        cache.Add(TranslationCache.MakeKey("m", "c"), "3");        // evicts "b" (least recent)
        Check.True(!cache.TryGet(TranslationCache.MakeKey("m", "b"), out _), "b evicted");
        Check.True(cache.TryGet(TranslationCache.MakeKey("m", "c"), out _), "c kept");
        Check.True(!cache.TryGet(TranslationCache.MakeKey("other-model", "c"), out _), "model is part of key");
        return Task.CompletedTask;
    }),
    ("client: streams pieces, sends key in header, retries once without speed settings", async () =>
    {
        var handler = new FakeHandler();
        handler.Responses.Enqueue(Json(HttpStatusCode.BadRequest,
            """{"error":{"code":400,"message":"Invalid value at 'generation_config.thinking_config.thinking_level'","status":"INVALID_ARGUMENT"}}"""));
        handler.Responses.Enqueue(SseResponse(
            """{"candidates":[{"content":{"parts":[{"text":"හෙලෝ "}]}}]}""",
            """{"candidates":[{"content":{"parts":[{"text":"ලෝකය"}]},"finishReason":"STOP"}]}"""));

        var client = new GeminiClient(new HttpClient(handler));
        var pieces = new List<string>();
        await foreach (var p in client.StreamTranslationAsync("KEY123", "gemini-3.8-flash", "Hello world")) pieces.Add(p);

        Check.Equal("හෙලෝ ලෝකය", string.Concat(pieces));
        Check.Equal(2, handler.Requests.Count);
        var first = handler.Requests[0];
        Check.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-3.8-flash:streamGenerateContent?alt=sse", first.Url);
        Check.Equal("KEY123", first.ApiKey);
        Check.True(!first.Url.Contains("KEY123"), "key never in the URL");
        Check.True(first.Body.Contains("thinkingConfig"), "first try tuned");
        Check.True(!handler.Requests[1].Body.Contains("thinkingConfig"), "retry is plain");
    }),
    ("client: invalid key is reported, no retry", async () =>
    {
        var handler = new FakeHandler();
        handler.Responses.Enqueue(Json(HttpStatusCode.BadRequest,
            """{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT"}}"""));
        var client = new GeminiClient(new HttpClient(handler));
        var ex = await Check.ThrowsAsync<GeminiException>(async () =>
        {
            await foreach (var _ in client.StreamTranslationAsync("bad", "gemini-3.5-flash-lite", "x")) { }
        });
        Check.Equal(GeminiErrorKind.InvalidKey, ex.Kind);
        Check.Equal(1, handler.Requests.Count);
    }),
    ("client: network failure becomes a Network error", async () =>
    {
        var handler = new FakeHandler { ThrowOnSend = new HttpRequestException("No such host is known.") };
        var client = new GeminiClient(new HttpClient(handler));
        var ex = await Check.ThrowsAsync<GeminiException>(() => client.ListModelsAsync("k"));
        Check.Equal(GeminiErrorKind.Network, ex.Kind);
    }),
    ("client: model list follows page tokens", async () =>
    {
        var handler = new FakeHandler();
        handler.Responses.Enqueue(Json(HttpStatusCode.OK, """{"models":[{"name":"models/gemini-3.8-flash","supportedGenerationMethods":["generateContent"]}],"nextPageToken":"p2"}"""));
        handler.Responses.Enqueue(Json(HttpStatusCode.OK, """{"models":[{"name":"models/gemini-3.5-flash-lite","supportedGenerationMethods":["generateContent"]}]}"""));
        var models = await new GeminiClient(new HttpClient(handler)).ListModelsAsync("k");
        Check.Equal(2, models.Count);
        Check.True(handler.Requests[1].Url.EndsWith("&pageToken=p2"), "second page requested");
    }),
    ("client: cancellation stops the stream", async () =>
    {
        var handler = new FakeHandler();
        handler.Responses.Enqueue(SseResponse("""{"candidates":[{"content":{"parts":[{"text":"a"}]}}]}"""));
        var client = new GeminiClient(new HttpClient(handler));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Check.ThrowsAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in client.StreamTranslationAsync("k", "gemini-3.5-flash-lite", "x", cts.Token)) { }
        });
    }),
};

var failed = 0;
foreach (var (name, run) in tests)
{
    try
    {
        await run();
        Console.WriteLine($"  PASS  {name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"  FAIL  {name}\n        {ex.GetType().Name}: {ex.Message}");
    }
}
Console.WriteLine(failed == 0 ? $"\nAll {tests.Count} tests passed." : $"\n{failed} of {tests.Count} tests failed.");
return failed == 0 ? 0 : 1;

// ---------------------------------------------------------------- helpers

static IEnumerable<string> Sse(params string[] events)
{
    foreach (var e in events)
    {
        yield return "data: " + e;
        yield return "";
    }
}

static HttpResponseMessage Json(HttpStatusCode status, string body) =>
    new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

static HttpResponseMessage SseResponse(params string[] events)
{
    var text = string.Concat(events.Select(e => "data: " + e + "\r\n\r\n"));
    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "text/event-stream") };
}

sealed class FakeHandler : HttpMessageHandler
{
    public Queue<HttpResponseMessage> Responses { get; } = new();
    public List<(string Url, string? ApiKey, string Body)> Requests { get; } = new();
    public Exception? ThrowOnSend { get; init; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (ThrowOnSend is not null) throw ThrowOnSend;
        var key = request.Headers.TryGetValues("x-goog-api-key", out var values) ? values.Single() : null;
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        Requests.Add((request.RequestUri!.ToString(), key, body));
        return Responses.Dequeue();
    }
}

static class Check
{
    public static void True(bool condition, string what)
    {
        if (!condition) throw new Exception("Expected true: " + what);
    }

    public static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"Expected <{expected}> but got <{actual}>");
    }

    public static T Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T ex) { return ex; }
        throw new Exception($"Expected {typeof(T).Name}");
    }

    public static async Task<T> ThrowsAsync<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T ex) { return ex; }
        throw new Exception($"Expected {typeof(T).Name}");
    }
}
