using System.Text.Json;
using System.Text.Json.Nodes;

namespace SinhalaTranslator.Core;

public enum GeminiErrorKind
{
    InvalidKey,
    RateLimited,
    ModelNotFound,
    Blocked,
    RegionNotSupported,
    ServerError,
    Network,
    Other,
}

public sealed class GeminiException : Exception
{
    public GeminiErrorKind Kind { get; }
    public int? StatusCode { get; }

    public GeminiException(GeminiErrorKind kind, string message, int? statusCode = null, Exception? inner = null)
        : base(message, inner)
    {
        Kind = kind;
        StatusCode = statusCode;
    }
}

/// <summary>What the popup shows for a failure.</summary>
public sealed record UserMessage(string Title, string Detail, bool OfferSettings);

public static class GeminiErrors
{
    public static GeminiException FromHttp(int status, string body)
    {
        string? message = null, statusName = null;
        try
        {
            var error = JsonNode.Parse(body)?["error"];
            message = (string?)error?["message"];
            statusName = (string?)error?["status"];
        }
        catch (JsonException)
        {
            // Not JSON (for example an HTML error page from a proxy).
        }

        message ??= $"HTTP {status}";
        var lower = message.ToLowerInvariant();

        GeminiErrorKind kind;
        if (lower.Contains("api key") || lower.Contains("api_key") || status is 401 || statusName == "UNAUTHENTICATED")
            kind = GeminiErrorKind.InvalidKey;
        else if (lower.Contains("location is not supported") || lower.Contains("not available in your country"))
            kind = GeminiErrorKind.RegionNotSupported;
        else if (status == 403 || statusName == "PERMISSION_DENIED")
            kind = GeminiErrorKind.InvalidKey;
        else if (status == 404 || statusName == "NOT_FOUND")
            kind = GeminiErrorKind.ModelNotFound;
        else if (status == 429 || statusName == "RESOURCE_EXHAUSTED")
            kind = GeminiErrorKind.RateLimited;
        else if (status >= 500)
            kind = GeminiErrorKind.ServerError;
        else
            kind = GeminiErrorKind.Other;

        return new GeminiException(kind, message, status);
    }

    /// <summary>True when a 400 error is about our optional speed settings, so a plain retry may work.</summary>
    public static bool MentionsGenerationConfig(string body)
    {
        var b = body.ToLowerInvariant();
        return b.Contains("thinking") || b.Contains("temperature") || b.Contains("generation_config")
               || b.Contains("generationconfig");
    }

    /// <summary>Turns any failure during OCR or translation into a short message for the popup.</summary>
    public static UserMessage Describe(Exception ex) => ex switch
    {
        GeminiException { Kind: GeminiErrorKind.InvalidKey } =>
            new("Your API key isn't working", "Google rejected the key. Open Settings and paste a new key from Google AI Studio.", true),
        GeminiException { Kind: GeminiErrorKind.RateLimited } =>
            new("Too many requests", "You've reached Gemini's free limit for now. Wait a minute and try again.", false),
        GeminiException { Kind: GeminiErrorKind.ModelNotFound } g =>
            new("Model not available", $"Your key can't use this model. Open Settings and pick another one. ({g.Message})", true),
        GeminiException { Kind: GeminiErrorKind.Blocked } g =>
            new("Couldn't translate this text", g.Message, false),
        GeminiException { Kind: GeminiErrorKind.RegionNotSupported } =>
            new("Gemini isn't available here", "Google says the Gemini API isn't available in your region.", false),
        GeminiException { Kind: GeminiErrorKind.ServerError } =>
            new("Gemini isn't responding", "Google's service had a problem. Try again in a moment.", false),
        GeminiException { Kind: GeminiErrorKind.Network } =>
            new("No connection", "Couldn't reach Gemini. Check your internet connection and try again.", false),
        GeminiException g =>
            new("Translation failed", g.Message, false),
        HttpRequestException or IOException =>
            new("No connection", "Couldn't reach Gemini. Check your internet connection and try again.", false),
        _ =>
            new("Something went wrong", ex.Message, false),
    };
}
