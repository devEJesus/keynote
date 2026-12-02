using NetNote.Core.Abstractions;

namespace NetNote.Services;

public sealed class LocalDeviceInfo : IDeviceInfo
{
    public string Id { get; }

    public LocalDeviceInfo()
    {
        // Generated once, then reused on every launch
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetNote", "device-id");

        if (File.Exists(path))
        {
            Id = File.ReadAllText(path).Trim();
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Id = Guid.NewGuid().ToString("D");
            File.WriteAllText(path, Id);
        }
    }
}