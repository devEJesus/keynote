using NetNote.Dialogs;
using NetNote.Settings;

namespace NetNote.UiTests;

/// <summary>Dialogs answer as told: Confirm returns <see cref="ConfirmAnswer"/>; errors are collected.</summary>
public sealed class FakeDialogs : IDialogService
{
    public bool ConfirmAnswer { get; set; } = true;
    public List<string> Errors { get; } = [];
    public string? FolderToPick { get; set; }

    public Task<bool> ConfirmAsync(string title, string message, string confirmText) => Task.FromResult(ConfirmAnswer);

    public Task ShowErrorAsync(string title, string message)
    {
        Errors.Add($"{title}: {message}");
        return Task.CompletedTask;
    }

    public Task<string?> PickImageAsync() => Task.FromResult<string?>(null);
    public Task<string?> PickFolderAsync(string title) => Task.FromResult(FolderToPick);
    public string? FileToPick { get; set; }
    public Task<string?> PickFileAsync(string title, string kindName, string pattern) => Task.FromResult(FileToPick);
    public Task<string?> PickSaveFileAsync(string title, string suggestedName, string kindName, string pattern) =>
        Task.FromResult(FileToPick);
    public Task OpenUrlAsync(Uri url) => Task.CompletedTask;
    public Task OpenFolderAsync(string path) => Task.CompletedTask;
}

/// <summary>An in-memory clipboard.</summary>
public sealed class FakeClipboard : IClipboardService
{
    public string? Text { get; set; }
    public string? ImageFile { get; set; }

    public Task SetTextAsync(string text)
    {
        Text = text;
        return Task.CompletedTask;
    }

    public Task<string?> GetTextAsync() => Task.FromResult(Text);

    public Task<(string Path, bool IsTemporary)?> GetImageFileAsync() =>
        Task.FromResult<(string, bool)?>(ImageFile is null ? null : (ImageFile, false));
}

public sealed class FakeSettings : ISettingsStore
{
    public AppSettings Current { get; private set; } = new();

    public Task SaveAsync(AppSettings settings)
    {
        Current = settings;
        return Task.CompletedTask;
    }
}

public sealed class FakeTheme : IThemeService
{
    public AppSettings? Applied { get; private set; }
    public void Apply(AppSettings settings) => Applied = settings;
}

/// <summary>Never finds an update (tests don't go online).</summary>
public sealed class FakeUpdates : NetNote.Updates.IUpdateService
{
    public string? NewerVersion { get; set; }
    public bool Installed { get; private set; }

    public string? CurrentVersion => "0.1.0";
    public Task<string?> DownloadNewerVersionAsync() => Task.FromResult(NewerVersion);
    public void InstallAndRestart() => Installed = true;
    public void InstallOnExit() => Installed = true;
}
