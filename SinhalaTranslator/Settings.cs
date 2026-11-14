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

    [JsonIgnore]
    public string? ApiKey
    {
        get
        {
            if (string.IsNullOrEmpty(EncryptedApiKey)) return null;
            try
            {
                var bytes = ProtectedData.Unprotect(Convert.FromBase64String(EncryptedApiKey), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(bytes);
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                return null;   // copied from another PC/user, or damaged: ask for the key again
            }
        }
        set
        {
            EncryptedApiKey = string.IsNullOrWhiteSpace(value)
                ? null
                : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Trim()), Entropy, DataProtectionScope.CurrentUser));
        }
    }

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
