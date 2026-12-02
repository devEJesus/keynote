namespace NetNote.Dialogs;

/// <summary>
/// Lets ViewModels ask the user something without knowing about windows.
/// ViewModels depend on this interface; the implementation (which creates windows) lives in the app.
/// </summary>
public interface IDialogService
{
    /// <summary>Shows a confirmation dialog. True if the user confirmed; false if they cancelled or closed it.</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText);

    /// <summary>Shows an error message with a single OK button.</summary>
    Task ShowErrorAsync(string title, string message);
}
