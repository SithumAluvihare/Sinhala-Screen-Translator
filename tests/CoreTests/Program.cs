using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using SinhalaTranslator.Core;
using SinhalaTranslator.Core.Voice;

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
    ("voice: setup message asks for Sinhala audio with both transcripts", () =>
    {
        var setup = JsonNode.Parse(LiveProtocol.BuildSetup(null))!["setup"]!;
        Check.Equal("models/" + LiveProtocol.DefaultModel, (string?)setup["model"]);
        Check.Equal("AUDIO", (string?)setup["generationConfig"]!["responseModalities"]![0]);
        Check.Equal("si", (string?)setup["generationConfig"]!["translationConfig"]!["targetLanguageCode"]);
        Check.Equal(false, (bool?)setup["generationConfig"]!["translationConfig"]!["echoTargetLanguage"]);
        Check.True(setup["inputAudioTranscription"] is JsonObject && setup["outputAudioTranscription"] is JsonObject, "transcripts");
        Check.Equal("models/my-model", (string?)JsonNode.Parse(LiveProtocol.BuildSetup(" models/my-model "))!["setup"]!["model"]);
        return Task.CompletedTask;
    }),
    ("voice: audio message carries Base64 PCM at 16 kHz", () =>
    {
        var msg = JsonNode.Parse(LiveProtocol.BuildAudioMessage(new byte[] { 1, 2, 3, 250 }))!["realtimeInput"]!["audio"]!;
        Check.Equal(Convert.ToBase64String(new byte[] { 1, 2, 3, 250 }), (string?)msg["data"]);
        Check.Equal("audio/pcm;rate=16000", (string?)msg["mimeType"]);
        Check.True(LiveProtocol.BuildUri("a b+c").AbsoluteUri.EndsWith("?key=a%20b%2Bc"), "key escaped in the address");
        return Task.CompletedTask;
    }),
    ("voice: server messages are parsed", () =>
    {
        Check.True(LiveProtocol.Parse("""{"setupComplete":{}}""")!.SetupComplete, "setup complete");
        Check.True(LiveProtocol.Parse("""{"goAway":{"timeLeft":"10s"}}""")!.GoAway, "go away");
        Check.True(LiveProtocol.Parse("not json") is null, "garbage ignored");
        var pcm = Convert.ToBase64String(new byte[] { 0, 1, 2, 3 });
        var msg = LiveProtocol.Parse("{\"serverContent\":{\"inputTranscription\":{\"text\":\"Hello \"},\"outputTranscription\":{\"text\":\"ආයුබෝවන්\"}," +
                                     "\"modelTurn\":{\"parts\":[{\"inlineData\":{\"mimeType\":\"audio/pcm;rate=24000\",\"data\":\"" + pcm + "\"}}]},\"turnComplete\":true}}")!;
        Check.Equal("Hello ", msg.InputText);
        Check.Equal("ආයුබෝවන්", msg.OutputText);
        Check.Equal(1, msg.Audio.Count);
        Check.Equal(24000, msg.Audio[0].SampleRate);
        Check.Equal(4, msg.Audio[0].Pcm.Length);
        Check.True(msg.TurnComplete && !msg.Interrupted && msg.HasContent, "flags");
        Check.Equal(24000, LiveProtocol.SampleRateOf("audio/pcm"));
        Check.Equal(16000, LiveProtocol.SampleRateOf("audio/pcm;rate=16000"));
        return Task.CompletedTask;
    }),
    ("voice: closes are classified as fatal or retryable", () =>
    {
        Check.Equal(CloseKind.Key, LiveProtocol.ClassifyClose(1008, "API key not valid. Please pass a valid API key.").Kind);
        Check.Equal(CloseKind.Model, LiveProtocol.ClassifyClose(1008, "models/x is not found for API version v1beta").Kind);
        Check.Equal(CloseKind.Quota, LiveProtocol.ClassifyClose(1011, "You exceeded your current quota").Kind);
        Check.True(LiveProtocol.ClassifyClose(1008, "").Fatal, "policy violation is fatal");
        var drop = LiveProtocol.ClassifyClose(1006, "");
        Check.True(!drop.Fatal && drop.Kind == CloseKind.Network, "network drop retries");
        return Task.CompletedTask;
    }),
    ("voice: newer AQ. keys get a clear explanation", () =>
    {
        var rejected = LiveProtocol.ClassifyClose(1008, "API key not valid. Please pass a valid API key.");
        Check.True(LiveProtocol.ExplainKeyRejection(rejected, "AQ.Ab123").Message.Contains("AIza"), "AQ key explained");
        Check.Equal(rejected, LiveProtocol.ExplainKeyRejection(rejected, "AIzaSy123"));
        var quota = LiveProtocol.ClassifyClose(1011, "quota exceeded");
        Check.Equal(quota, LiveProtocol.ExplainKeyRejection(quota, "AQ.Ab123"));
        return Task.CompletedTask;
    }),
    ("voice: downsampler makes 100 ms chunks of 16 kHz mono", () =>
    {
        var down = new PcmDownsampler(48000, 2);
        var chunks = new List<(byte[] Pcm, float Rms)>();
        down.ChunkReady += (pcm, rms) => chunks.Add((pcm, rms));
        var stereo = new float[48000 * 2 / 10 * 2];      // 200 ms of 48 kHz stereo at half volume
        Array.Fill(stereo, 0.5f);
        down.Write(stereo);
        Check.Equal(2, chunks.Count);
        Check.Equal(PcmDownsampler.ChunkSamples * 2, chunks[0].Pcm.Length);
        Check.Equal((short)16383, BitConverter.ToInt16(chunks[0].Pcm, 0));
        Check.True(Math.Abs(chunks[0].Rms - 0.5f) < 0.001f, "rms");
        return Task.CompletedTask;
    }),
    ("voice: lag meter uses the smallest backlog in the window", () =>
    {
        var lag = new LagMeter();
        lag.Add(0, 3);
        lag.Add(1, 0.5);
        Check.Equal(LagState.Ok, lag.State);
        lag.Add(7, 5);        // the 0.5 s sample is now older than the window
        lag.Add(8, 4.2);
        Check.Equal(LagState.Far, lag.State);
        Check.Equal("4.0", lag.RoundedSeconds);
        lag.Add(14, 2);
        Check.Equal(LagState.Behind, lag.State);
        return Task.CompletedTask;
    }),
    ("voice: transcript closes turns on completion or after quiet", () =>
    {
        var t = new Transcript();
        var now = new DateTime(2026, 1, 1, 9, 0, 0);
        t.AppendEnglish(" Hello", now);
        t.AppendSinhala("ආයුබෝවන් ", now);
        Check.True(!t.Tick(now.AddSeconds(2)), "still live");
        Check.True(t.Tick(now.AddSeconds(4)), "closed after quiet");
        Check.Equal("Hello", t.Turns[0].English);
        Check.True(!t.Turns[0].IsLive, "finished");
        t.AppendEnglish("Second", now.AddSeconds(5));
        t.Finish();
        t.AppendEnglish("   ", now.AddSeconds(6));
        t.Finish();          // an empty turn is dropped
        Check.Equal(2, t.Turns.Count);
        Check.Equal("Hello" + Environment.NewLine + "ආයුබෝවන්" + Environment.NewLine + Environment.NewLine + "Second", t.ToText());
        return Task.CompletedTask;
    }),
    ("voice translator: connects, sends audio only when ready", () =>
    {
        var (lt, sessions, _) = VoiceTest.NewTranslator();
        var statuses = new List<VoiceStatus>();
        lt.StatusChanged += (s, _) => statuses.Add(s);
        lt.Start();
        Check.Equal(1, sessions.Count);
        Check.True(!lt.SendAudio(new byte[2]), "not ready yet");
        sessions[0].BecomeReady();
        Check.True(lt.SendAudio(new byte[2]), "sent");
        Check.Equal(1, sessions[0].Sent);
        Check.Equal(VoiceStatus.Live, statuses[^1]);
        lt.Stop();
        Check.True(sessions[0].ClosedByUs, "closed on stop");
        Check.Equal(VoiceStatus.Stopped, statuses[^1]);
        return Task.CompletedTask;
    }),
    ("voice translator: goAway switches to a new session without a gap", () =>
    {
        var (lt, sessions, clock) = VoiceTest.NewTranslator();
        var messages = 0;
        lt.Message += _ => messages++;
        lt.Start();
        sessions[0].BecomeReady();
        sessions[0].SendGoAway();
        Check.Equal(2, sessions.Count);
        lt.SendAudio(new byte[2]);
        Check.Equal(1, sessions[0].Sent);              // old one still carries audio until the new one is ready
        sessions[1].BecomeReady();
        lt.SendAudio(new byte[2]);
        Check.Equal(1, sessions[1].Sent);
        Check.Equal(LiveSessionState.Draining, sessions[0].State);
        sessions[0].SendText("last words");              // the old session's last words still arrive
        Check.Equal(1, messages);
        clock.Advance(LiveTranslator.DrainTime);
        Check.True(sessions[0].ClosedByUs, "old session closed after draining");
        Check.Equal(VoiceStatus.Live, lt.Status);
        return Task.CompletedTask;
    }),
    ("voice translator: network drops retry with back-off, then give up", () =>
    {
        var (lt, sessions, clock) = VoiceTest.NewTranslator();
        string? error = null;
        lt.StatusChanged += (s, m) => { if (s == VoiceStatus.Error) error = m; };
        lt.Start();
        sessions[0].BecomeReady();
        for (var i = 1; i <= LiveTranslator.MaxRetries; i++)
        {
            sessions[^1].Drop();
            Check.Equal(VoiceStatus.Reconnecting, lt.Status);
            clock.Advance(LiveTranslator.RetryDelay(i));
            Check.Equal(i + 1, sessions.Count);
        }
        sessions[^1].Drop();
        Check.Equal(VoiceStatus.Error, lt.Status);
        Check.True(!lt.IsRunning && error is not null, "stopped with a message");
        return Task.CompletedTask;
    }),
    ("voice translator: a rejected key stops at once", () =>
    {
        var (lt, sessions, clock) = VoiceTest.NewTranslator();
        string? error = null;
        lt.StatusChanged += (s, m) => { if (s == VoiceStatus.Error) error = m; };
        lt.Start();
        sessions[0].Reject(LiveProtocol.ClassifyClose(1008, "API key not valid"));
        clock.Advance(TimeSpan.FromSeconds(30));
        Check.Equal(1, sessions.Count);
        Check.True(error!.Contains("API key"), "key message");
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

static class VoiceTest
{
    public static (LiveTranslator Translator, List<FakeSession> Sessions, ManualClock Clock) NewTranslator()
    {
        var sessions = new List<FakeSession>();
        var clock = new ManualClock();
        var translator = new LiveTranslator(() =>
        {
            var s = new FakeSession();
            sessions.Add(s);
            return s;
        }, clock.Schedule);
        return (translator, sessions, clock);
    }
}

/// <summary>Runs scheduled actions when the test moves time forward.</summary>
sealed class ManualClock
{
    private readonly List<(TimeSpan Due, Action Action)> _pending = new();
    private TimeSpan _now;

    public IDisposable? Schedule(TimeSpan delay, Action action)
    {
        _pending.Add((_now + delay, action));
        return null;
    }

    public void Advance(TimeSpan by)
    {
        _now += by;
        foreach (var item in _pending.Where(p => p.Due <= _now).ToList())
        {
            _pending.Remove(item);
            item.Action();
        }
    }
}

/// <summary>A Live session the test drives by hand.</summary>
sealed class FakeSession : ILiveSession
{
    public LiveSessionState State { get; private set; } = LiveSessionState.Connecting;
    public int Sent { get; private set; }
    public bool ClosedByUs { get; private set; }

    public event Action<ILiveSession>? Ready;
    public event Action<ILiveSession>? GoingAway;
    public event Action<ILiveSession, LiveMessage>? Message;
    public event Action<ILiveSession, CloseInfo>? Closed;

    public void Start() { }

    public bool TrySendAudio(byte[] pcm16k)
    {
        if (State != LiveSessionState.Ready) return false;
        Sent++;
        return true;
    }

    public void BeginDrain() { if (State == LiveSessionState.Ready) State = LiveSessionState.Draining; }

    public void Close(string why)
    {
        State = LiveSessionState.Closed;
        ClosedByUs = true;
    }

    public void BecomeReady()
    {
        State = LiveSessionState.Ready;
        Ready?.Invoke(this);
    }

    public void SendGoAway() => GoingAway?.Invoke(this);

    public void SendText(string sinhala) => Message?.Invoke(this, new LiveMessage { OutputText = sinhala });

    public void Drop() => Reject(new CloseInfo(false, CloseKind.Network, ""));

    public void Reject(CloseInfo info)
    {
        State = LiveSessionState.Closed;
        Closed?.Invoke(this, info);
    }
}
