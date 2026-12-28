using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Models;
using NetNote.Core.Services;

namespace NetNote.ViewModels;

/// <summary>The small box of quick capture: one line of text, Enter adds it to today's page.</summary>
public partial class QuickCaptureViewModel(QuickCaptureService capture) : ViewModelBase
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Text { get; set; } = "";

    /// <summary>Set when saving failed (the box stays open so nothing typed is lost).</summary>
    [ObservableProperty] public partial string? Error { get; private set; }

    /// <summary>The note was added (the page it went to) or there was nothing to add (null): the window can close.</summary>
    public event Action<Page?>? Done;

    private bool CanSave() => !string.IsNullOrWhiteSpace(Text);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        try
        {
            Error = null;
            var text = Text;
            var page = await Task.Run(() => capture.AddToTodayAsync(text));
            Done?.Invoke(page);
        }
        catch (Exception e)
        {
            Error = "Couldn't save the note: " + e.Message;
        }
    }

    [RelayCommand]
    private void Cancel() => Done?.Invoke(null);
}
