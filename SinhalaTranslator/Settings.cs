using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SinhalaTranslator;

/// <summary>
/// User settings, stored in %LOCALAPPDATA%\SinhalaTranslator\settings.json.
/// The API key is encrypted with Windows DPAPI, so only this Windows account can read it.
/// </summary>
public sealed class AppSettings
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SinhalaScreenTranslator.v1");

    /// <summary>DPAPI-encrypted API key, Base64. Never the plain key.</summary>
    public string? EncryptedApiKey { get; set; }

    public string? Model { get; set; }

    public bool ShowEnglishByDefault { get; set; }

    /// <summary>Name of the chosen shortcut, for example "Ctrl+Shift+T". Null means the default.</summary>
    public string? Hotkey { get; set; }

    // ---- dashboard

    /// <summary>The app version whose "what's new" message the student has seen, for example "2.0".</summary>
    public string? LastSeenVersion { get; set; }

    /// <summary>"translate" or "voice": the mode the dashboard opens on.</summary>
    public string? LastMode { get; set; }

    /// <summary>The day the counters below belong to (yyyy-MM-dd). Only counts are kept, never the text.</summary>
    public string? StatsDate { get; set; }
    public int TranslatedToday { get; set; }
    public int LookedUpToday { get; set; }

    /// <summary>Counts one finished translation, explanation or word lookup for today.</summary>
    public void RecordResult(Core.TranslationMode mode, DateTime now)
    {
        RolloverStats(now);
        if (mode == Core.TranslationMode.WordLookup) LookedUpToday++;
        else TranslatedToday++;
    }

    /// <summary>Starts the counters from zero on a new day.</summary>
    public void RolloverStats(DateTime now)
    {
        var today = now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (StatsDate == today) return;
        StatsDate = today;
        TranslatedToday = 0;
        LookedUpToday = 0;
    }

    // ---- Sinhala voice

    /// <summary>Live API model for speech translation. Null means the default.</summary>
    public string? VoiceModel { get; set; }

    /// <summary>"computer" or "microphone".</summary>
    public string? VoiceSource { get; set; }

    public bool VoiceMuted { get; set; }

    /// <summary>0 to 1. Null means full volume.</summary>
    public double? VoiceVolume { get; set; }

    /// <summary>How loud other apps play while the Sinhala voice speaks (0.1 to 1). Null means the default.</summary>
    public double? VoiceDuckLevel { get; set; }

    [JsonIgnore]
    public string? ApiKey
    {
        get => Decrypt(EncryptedApiKey);
        set => EncryptedApiKey = Encrypt(value);
    }

    /// <summary>
    /// DPAPI-encrypted key used only for Sinhala voice. Optional: Google's newer "AQ." keys don't work for
    /// live audio yet, so a student can add an older "AIza" key here.
    /// </summary>
    public string? EncryptedVoiceKey { get; set; }

    [JsonIgnore]
    public string? VoiceApiKey
    {
        get => Decrypt(EncryptedVoiceKey);
        set => EncryptedVoiceKey = Encrypt(value);
    }

    /// <summary>The key Sinhala voice should use: the voice key if there is one, otherwise the main key.</summary>
    [JsonIgnore]
    public string? KeyForVoice => VoiceApiKey ?? ApiKey;

    private static string? Decrypt(string? encrypted)
    {
        if (string.IsNullOrEmpty(encrypted)) return null;
        try
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(encrypted), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;   // copied from another PC/user, or damaged: ask for the key again
        }
    }

    private static string? Encrypt(string? plain) =>
        string.IsNullOrWhiteSpace(plain)
            ? null
            : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain.Trim()), Entropy, DataProtectionScope.CurrentUser));

    /// <summary>"••••abcd" for showing which key is saved without revealing it.</summary>
    [JsonIgnore]
    public string? MaskedApiKey
    {
        get
        {
            var key = ApiKey;
            return key is null ? null : "••••••••" + (key.Length > 4 ? key[^4..] : key);
        }
    }

    [JsonIgnore]
    public string? MaskedVoiceKey
    {
        get
        {
            var key = VoiceApiKey;
            return key is null ? null : "••••••••" + (key.Length > 4 ? key[^4..] : key);
        }
    }
}

public static class SettingsStore
{
    private static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SinhalaTranslator");

    private static readonly string FilePath = Path.Combine(Folder, "settings.json");

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Unreadable settings: start fresh rather than crash.
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Folder);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options));
        File.Move(temp, FilePath, overwrite: true);
    }
}
