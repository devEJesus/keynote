namespace NetNote.Settings;

/// <summary>Where the notes live: "NetNote" in the user's local app data, or the folder named by NETNOTE_DATA.</summary>
public static class AppFolder
{
    // NETNOTE_DATA is for trying the app on a copy of the notes, or keeping them somewhere else
    public static string Path { get; } = Environment.GetEnvironmentVariable("NETNOTE_DATA") is { Length: > 0 } custom
        ? System.IO.Path.GetFullPath(custom)
        : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetNote");
}
