namespace SinhalaTranslator.Core;

/// <summary>What the popup shows for the selected English text.</summary>
public enum TranslationMode
{
    /// <summary>A faithful Sinhala translation.</summary>
    Translate,

    /// <summary>A dictionary entry for a single word or short phrase.</summary>
    WordLookup,

    /// <summary>A short explanation in simple Sinhala, as a teacher would give.</summary>
    Explain,
}

/// <summary>The instructions sent to Gemini for each mode, and the rule that picks a mode.</summary>
public static class Prompts
{
    private const string OcrNote =
        "The text was read from the screen with OCR, so it may contain small recognition mistakes; " +
        "infer the intended words. ";

    public const string Translate =
        "You translate English text into clear, natural Sinhala for Sri Lankan students. " +
        OcrNote +
        "Keep numbers, units, formulas, equations, code, URLs, names and technical terms " +
        "(for example voltage, MOSFET, PID controller, setpoint) in English inside the Sinhala sentence. " +
        "Keep the paragraph structure. Reply with the Sinhala translation only, with no notes or explanations.";

    public const string WordLookup =
        "You are an English to Sinhala dictionary for Sri Lankan students. " +
        "The user gives one English word or short phrase. " + OcrNote +
        "Reply in plain text with no Markdown symbols, in exactly this layout:\n" +
        "Line 1: the English word, then its part of speech in Sinhala inside brackets.\n" +
        "Line 2: its most common Sinhala meanings, separated by commas, most common first.\n" +
        "Then a blank line, then one or two short sentences in simple Sinhala saying what it means.\n" +
        "Then a blank line, then one short English example sentence, and on the next line its Sinhala translation.\n" +
        "If it is a technical or scientific term, give the meaning used in that field. Keep the whole reply short.";

    public const string Explain =
        "You help Sri Lankan students understand English study material. " + OcrNote +
        "Explain what the given text means in simple, clear Sinhala, the way a good teacher would: " +
        "the main idea first, then the key points in short sentences. " +
        "Do not translate word for word. " +
        "Keep numbers, units, formulas, code and technical terms in English, and briefly say what each important term means. " +
        "Reply in plain text with no Markdown symbols and no introduction.";

    public static string For(TranslationMode mode) => mode switch
    {
        TranslationMode.WordLookup => WordLookup,
        TranslationMode.Explain => Explain,
        _ => Translate,
    };

    /// <summary>
    /// One to three short words with no sentence punctuation get a dictionary entry; anything longer is translated.
    /// </summary>
    public static TranslationMode ModeFor(string english)
    {
        var text = english.Trim();
        if (text.Length == 0 || text.Length > 40) return TranslationMode.Translate;
        if (text.IndexOfAny(new[] { '.', '!', '?', ':', ';', '\n', '=' }) >= 0) return TranslationMode.Translate;

        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 3) return TranslationMode.Translate;

        // A number or symbol on its own has no dictionary meaning.
        return text.Any(char.IsLetter) && !text.Any(char.IsDigit)
            ? TranslationMode.WordLookup
            : TranslationMode.Translate;
    }
}
