namespace NetNote.ViewModels;

/// <summary>
/// Texts shown by the dialog. Nothing changes while it's open, so no observable properties.
/// With <paramref name="canCancel"/> false it's a plain message box (one button).
/// </summary>
public sealed class ConfirmDialogViewModel(string title, string message, string confirmText, bool canCancel)
    : ViewModelBase
{
    public string Title { get; } = title;
    public string Message { get; } = message;
    public string ConfirmText { get; } = confirmText;
    public bool CanCancel { get; } = canCancel;
}
