using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Models;
using NetNote.Core.Services;
using NetNote.Dialogs;

namespace NetNote.ViewModels;

/// <summary>The trash: deleted pages, each with Restore and Delete forever; and Empty trash.</summary>
public partial class TrashViewModel(PageService pages, IDialogService dialogs, SidebarViewModel sidebar) : ViewModelBase
{
    public ObservableCollection<TrashItemViewModel> Items { get; } = [];

    public bool IsEmpty => Items.Count == 0;

    // Runs when the trash is opened, so the list is always current
    [RelayCommand]
    private async Task LoadAsync()
    {
        var deleted = await Task.Run(() => pages.GetTrashAsync());

        Items.Clear();
        foreach (var page in deleted)
            Items.Add(new TrashItemViewModel(page, this));
        OnPropertyChanged(nameof(IsEmpty));
    }

    internal async Task DeleteForeverAsync(TrashItemViewModel item)
    {
        if (!await dialogs.ConfirmAsync("Delete forever",
                $"Delete \"{item.Title}\" and its subpages for good? This can't be undone.", "Delete forever"))
            return;

        await Task.Run(() => pages.DeleteForeverAsync(item.Id));
        Items.Remove(item);
        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private async Task EmptyAsync()
    {
        if (Items.Count == 0 || !await dialogs.ConfirmAsync("Empty trash",
                $"Delete the {Items.Count} page(s) in the trash for good? This can't be undone.", "Empty trash"))
            return;

        await Task.Run(() => pages.EmptyTrashAsync());
        Items.Clear();
        OnPropertyChanged(nameof(IsEmpty));
    }

    internal async Task RestoreAsync(TrashItemViewModel item)
    {
        await Task.Run(() => pages.RestoreAsync(item.Id));

        Items.Remove(item);
        OnPropertyChanged(nameof(IsEmpty));
        await sidebar.ShowRestoredPageAsync(item.Id);
    }
}

public partial class TrashItemViewModel(Page page, TrashViewModel trash) : ViewModelBase
{
    public Guid Id { get; } = page.Id;
    public string Title { get; } = page.Title;
    public string DeletedText { get; } = $"Deleted {page.DeletedAt?.ToLocalTime():g}";

    [RelayCommand]
    private Task RestoreAsync() => trash.RestoreAsync(this);

    [RelayCommand]
    private Task DeleteForeverAsync() => trash.DeleteForeverAsync(this);
}
