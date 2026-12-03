using System.IO;
using System.Text.Json;
using NAudio.CoreAudioApi;

namespace SinhalaTranslator.Voice;

/// <summary>
/// Turns other apps (YouTube, Zoom...) down while the Sinhala voice speaks, and back up afterwards.
///
/// Windows remembers each app's volume, so a crash while apps are turned down would leave them quiet.
/// The original volumes are therefore written to a file before anything is changed, and
/// <see cref="RestoreLeftovers"/> puts them back the next time the app starts.
/// Use from the UI thread only.
/// </summary>
internal sealed class SoundDucker : IDisposable
{
    private static readonly string LeftoversFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SinhalaTranslator", "lowered-volumes.json");

    private readonly MMDeviceEnumerator _devices = new();
    private readonly Dictionary<string, Lowered> _lowered = new();   // by session instance id
    private readonly int _ownProcessId = Environment.ProcessId;

    private sealed record Lowered(AudioSessionControl Session, string AppId, float Original);

    /// <summary>The level currently applied: 1 is untouched, 0.2 is a fifth of each app's own volume.</summary>
    public float Level { get; private set; } = 1f;

    /// <summary>Sets every other app to <paramref name="level"/> times its own volume (1 restores them).</summary>
    public void Apply(float level)
    {
        level = Math.Clamp(level, 0f, 1f);
        if (level >= 0.999f)
        {
            Restore();
            return;
        }

        try
        {
            using var device = _devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var sessions = device.AudioSessionManager.Sessions;
            var current = new List<Lowered>();
            var added = false;
            for (var i = 0; i < sessions.Count; i++)
            {
                var session = sessions[i];
                if (session.IsSystemSoundsSession || session.GetProcessID == (uint)_ownProcessId) continue;

                var key = session.GetSessionInstanceIdentifier;
                if (!_lowered.TryGetValue(key, out var entry))
                {
                    entry = new Lowered(session, session.GetSessionIdentifier, session.SimpleAudioVolume.Volume);
                    _lowered[key] = entry;
                    added = true;
                }
                current.Add(entry);
            }

            // Save the original volumes before changing anything, so a crash can always be undone.
            if (added) SaveLeftovers();
            foreach (var entry in current) entry.Session.SimpleAudioVolume.Volume = entry.Original * level;
            Level = level;
        }
        catch (Exception)
        {
            // No output device, or it changed: leave the sound alone.
        }
    }

    /// <summary>Puts every app back to the volume it had before.</summary>
    public void Restore()
    {
        foreach (var entry in _lowered.Values)
        {
            try { entry.Session.SimpleAudioVolume.Volume = entry.Original; }
            catch (Exception) { /* that app has closed */ }
        }
        _lowered.Clear();
        Level = 1f;
        DeleteLeftovers();
    }

    /// <summary>
    /// Called at start-up: if the app closed unexpectedly while other apps were turned down,
    /// turn them back up. Entries for apps that aren't running are kept for next time.
    /// </summary>
    public static void RestoreLeftovers()
    {
        Dictionary<string, float>? saved;
        try
        {
            if (!File.Exists(LeftoversFile)) return;
            saved = JsonSerializer.Deserialize<Dictionary<string, float>>(File.ReadAllText(LeftoversFile));
        }
        catch (Exception)
        {
            TryDelete();
            return;
        }
        if (saved is null || saved.Count == 0)
        {
            TryDelete();
            return;
        }

        try
        {
            using var devices = new MMDeviceEnumerator();
            using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var sessions = device.AudioSessionManager.Sessions;
            for (var i = 0; i < sessions.Count; i++)
            {
                var id = sessions[i].GetSessionIdentifier;
                if (!saved.TryGetValue(id, out var original)) continue;
                sessions[i].SimpleAudioVolume.Volume = original;
                saved.Remove(id);
            }
        }
        catch (Exception)
        {
            return;   // try again next start
        }

        if (saved.Count == 0) TryDelete();
        else WriteFile(saved);
    }

    private void SaveLeftovers()
    {
        var map = new Dictionary<string, float>();
        foreach (var entry in _lowered.Values) map[entry.AppId] = entry.Original;
        WriteFile(map);
    }

    private static void WriteFile(Dictionary<string, float> map)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LeftoversFile)!);
            File.WriteAllText(LeftoversFile, JsonSerializer.Serialize(map));
        }
        catch (Exception) { /* best effort */ }
    }

    private static void DeleteLeftovers() => TryDelete();

    private static void TryDelete()
    {
        try { File.Delete(LeftoversFile); }
        catch (Exception) { /* best effort */ }
    }

    public void Dispose()
    {
        Restore();
        _devices.Dispose();
    }
}
