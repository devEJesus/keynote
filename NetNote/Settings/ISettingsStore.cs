namespace NetNote.Settings;

/// <summary>Reads and writes the app's settings.</summary>
public interface ISettingsStore
{
    /// <summary>The settings as last loaded or saved.</summary>
    AppSettings Current { get; }

    Task SaveAsync(AppSettings settings);
}
