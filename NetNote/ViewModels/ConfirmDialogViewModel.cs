namespace NetNote.ViewModels;

/// <summary>Texts shown by the confirmation dialog. Nothing changes while it's open, so no observable properties.</summary>
public sealed class ConfirmDialogViewModel(string title, string message, string confirmText) : ViewModelBase
{
    public string Title { get; } = title;
    public string Message { get; } = message;
    public string ConfirmText { get; } = confirmText;
}
