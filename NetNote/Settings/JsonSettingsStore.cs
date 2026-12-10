using System.Diagnostics;
using System.Text.Json;

namespace NetNote.Settings;

/// <summary>Settings in a small JSON file. Loaded once at startup; a missing or broken file means defaults.</summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private readonly string _path;
    private readonly SemaphoreSlim _saveLock = new(1, 1);

    public AppSettings Current { get; private set; }

    public JsonSettingsStore(string path)
    {
        _path = path;
        Current = Load(path);
    }

    // Synchronous on purpose: it's a tiny file, read once before the window opens
    private static AppSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJsonContext.Default.AppSettings) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.WriteLine($"Settings not loaded, using defaults: {e.Message}");
        }

        return new AppSettings();
    }

    public async Task SaveAsync(AppSettings settings)
    {
        Current = settings;

        await _saveLock.WaitAsync();
        try
        {
            // Write a temp file, then swap it in: a crash mid-write can't leave a half-written settings file
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tempPath = _path + ".tmp";
            await File.WriteAllTextAsync(tempPath, JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings));
            File.Move(tempPath, _path, overwrite: true);
        }
        finally
        {
            _saveLock.Release();
        }
    }
}
