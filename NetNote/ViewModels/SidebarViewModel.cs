using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Services;

namespace NetNote.ViewModels;

/// <summary>
/// The page tree in the sidebar: top-level pages, the current selection,
/// and the actions on pages (create, rename, ...).
/// </summary>
public partial class SidebarViewModel(PageService pages) : ViewModelBase
{
    public ObservableCollection<PageNodeViewModel> RootPages { get; } = [];

    // When the selection changes, commands that depend on it re-check whether they can run
    // (the menu item gets enabled/disabled automatically)
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateSubpageCommand))]
    [NotifyCanExecuteChangedFor(nameof(RenamePageCommand))]
    public partial PageNodeViewModel? SelectedPage { get; set; }

    private bool HasPageSelected => SelectedPage is { IsPlaceholder: false };

    [RelayCommand]
    private async Task LoadAsync()
    {
        var nodes = await PageNodeViewModel.LoadNodesAsync(pages, parentId: null);

        RootPages.Clear();
        foreach (var node in nodes)
            RootPages.Add(node);
    }

    [RelayCommand]
    private async Task CreatePageAsync()
    {
        // No title: the service gives the page its default title
        var page = await Task.Run(() => pages.CreateAsync(title: null, parentId: null));
        if (page is null)
            return;

        // New pages get the last sort key, so they go at the end
        var node = new PageNodeViewModel(pages, page, hasChildren: false);
        RootPages.Add(node);
        SelectedPage = node;
        node.BeginRename(); // let the user type a title right away
    }

    [RelayCommand(CanExecute = nameof(HasPageSelected))]
    private async Task CreateSubpageAsync()
    {
        var parent = SelectedPage!;

        var page = await Task.Run(() => pages.CreateAsync(title: null, parentId: parent.Id));
        if (page is null)
            return;

        var node = await parent.AddCreatedChildAsync(page);
        SelectedPage = node;
        node.BeginRename();
    }

    [RelayCommand(CanExecute = nameof(HasPageSelected))]
    private void RenamePage() => SelectedPage!.BeginRename();
}
