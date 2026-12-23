using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace NetNote.Dialogs;

public sealed class ClipboardService : IClipboardService
{
    private static readonly HashSet<string> ImageExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp" };

    private static IClipboard? Clipboard =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow?.Clipboard;

    public async Task SetTextAsync(string text)
    {
        if (Clipboard is { } clipboard)
            await clipboard.SetTextAsync(text);
    }

    public async Task<string?> GetTextAsync() =>
        Clipboard is { } clipboard ? await clipboard.TryGetTextAsync() : null;

    public async Task<(string Path, bool IsTemporary)?> GetImageFileAsync()
    {
        if (Clipboard is not { } clipboard)
            return null;

        // A file copied in Explorer
        if (await clipboard.TryGetFileAsync() is { } file
            && file.TryGetLocalPath() is { } path
            && ImageExtensions.Contains(Path.GetExtension(path)))
            return (path, false);

        // A picture (screenshot, image copied from a browser)
        if (await clipboard.TryGetBitmapAsync() is { } bitmap)
        {
            var tempPath = Path.Combine(Path.GetTempPath(), $"netnote-paste-{Guid.NewGuid():N}.png");
            bitmap.Save(tempPath, PngBitmapEncoderOptions.Default);
            return (tempPath, true);
        }

        return null;
    }
}
