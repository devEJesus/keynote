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

    /// <summary>The index <see cref="ChooseAsync"/> answers with (-1: closed without an answer).</summary>
    public int ChoiceAnswer { get; set; } = -1;

    /// <summary>The questions asked with several answers: message and the answers' texts.</summary>
    public List<(string Message, IReadOnlyList<string> Choices)> Questions { get; } = [];

    public Task<int> ChooseAsync(string title, string message, IReadOnlyList<string> choices)
    {
        Questions.Add((message, choices));
        return Task.FromResult(ChoiceAnswer);
    }

    public Task ShowErrorAsync(string title, string message)
    {
        Errors.Add($"{title}: {message}");
        return Task.CompletedTask;
    }

    public string? ImageToPick { get; set; }
    public Task<string?> PickImageAsync() => Task.FromResult(ImageToPick);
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

/// <summary>The time since the last key or mouse movement, as set by the test.</summary>
public sealed class FakeIdle : IIdleSource
{
    public TimeSpan? Idle { get; set; } = TimeSpan.Zero;
    public TimeSpan? GetIdleTime() => Idle;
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

/// <summary>The global hotkey, pressed by the test instead of the keyboard.</summary>
public sealed class FakeHotkey : IGlobalHotkey
{
    public event Action? Pressed;

    /// <summary>What registering answers (false: another program has the combination).</summary>
    public bool CanRegister { get; set; } = true;
    public bool IsRegistered { get; private set; }
    public int Registrations { get; private set; }

    public bool Register(Avalonia.Controls.Window window)
    {
        Registrations++;
        return IsRegistered = CanRegister;
    }

    public void Unregister() => IsRegistered = false;
    public void Press() => Pressed?.Invoke();
    public void Dispose() => Unregister();
}
