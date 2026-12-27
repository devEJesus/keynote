namespace NetNote.Dialogs;

/// <summary>
/// Lets ViewModels ask the user something without knowing about windows.
/// ViewModels depend on this interface; the implementation (which creates windows) lives in the app.
/// </summary>
public interface IDialogService
{
    /// <summary>Shows a confirmation dialog. True if the user confirmed; false if they cancelled or closed it.</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText);

    /// <summary>
    /// Asks a question with several answers (a button each, the first is the suggested one). Returns the chosen index;
    /// -1 if the dialog was closed without an answer.
    /// </summary>
    Task<int> ChooseAsync(string title, string message, IReadOnlyList<string> choices);

    /// <summary>Shows an error message with a single OK button.</summary>
    Task ShowErrorAsync(string title, string message);

    /// <summary>Lets the user pick an image file. Returns its local path, or null if cancelled.</summary>
    Task<string?> PickImageAsync();

    /// <summary>Lets the user pick a file of one kind (e.g. "*.zip"). Returns its local path, or null if cancelled.</summary>
    Task<string?> PickFileAsync(string title, string kindName, string pattern);

    /// <summary>Asks where to save a file. Returns the chosen local path, or null if cancelled.</summary>
    Task<string?> PickSaveFileAsync(string title, string suggestedName, string kindName, string pattern);

    /// <summary>Lets the user pick a folder. Returns its local path, or null if cancelled.</summary>
    Task<string?> PickFolderAsync(string title);

    /// <summary>Opens a web or mail link in the default app.</summary>
    Task OpenUrlAsync(Uri url);

    /// <summary>Opens a folder in the system's file manager (Explorer).</summary>
    Task OpenFolderAsync(string path);
}
