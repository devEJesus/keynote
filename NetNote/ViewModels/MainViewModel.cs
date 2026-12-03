using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using NetNote.Core.Models;
using NetNote.Core.Services;
using NetNote.Dialogs;

namespace NetNote.ViewModels;

/// <summary>
/// ViewModel for the main window. Owns the sidebar and the search box, and opens an editor
/// for whichever page is selected in the sidebar.
/// </summary>
public partial class MainViewModel : ViewModelBase
{
    private readonly BlockService _blocks;
    private readonly PageService _pages;
    private readonly IDialogService _dialogs;

    public SidebarViewModel Sidebar { get; }
    public SearchViewModel Search { get; }

    /// <summary>Editor for the selected page; null when nothing is selected.</summary>
    [ObservableProperty] public partial PageEditorViewModel? Editor { get; set; }

    public MainViewModel(
        SidebarViewModel sidebar, BlockService blocks, PageService pages, SearchService search, IDialogService dialogs)
    {
        _blocks = blocks;
        _pages = pages;
        _dialogs = dialogs;
        Sidebar = sidebar;
        Search = new SearchViewModel(search, OpenSearchResultAsync);

        // React to selection changes in the sidebar
        Sidebar.PropertyChanged += OnSidebarPropertyChanged;

        // A new page: its editor is already open (it was just selected); put the cursor in the title
        Sidebar.PageCreated += _ => Editor?.StartWriting();
    }

    /// <summary>Saves pending edits of the open page. Called before the app closes.</summary>
    public Task FlushAsync() => Editor?.FlushAsync() ?? Task.CompletedTask;

    private void OnSidebarPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SidebarViewModel.SelectedPage))
            return;

        if (Editor is { } previous)
        {
            // Save what was typed in the page we're leaving (its autosave would also do it, a bit later)
            _ = previous.FlushAsync();
            previous.Close();
        }

        Editor = Sidebar.SelectedPage is { IsPlaceholder: false } page
            ? new PageEditorViewModel(_blocks, _pages, _dialogs, page)
            : null;

        Editor?.LoadCommand.Execute(null);
    }

    private async Task OpenSearchResultAsync(SearchResult result)
    {
        if (!await Sidebar.RevealAsync(result.PageId))
            return; // the page is no longer in the tree (e.g. its parent was deleted)

        if (Editor is not { } editor || editor.Page.Id != result.PageId)
            return;

        // The editor may still be loading its blocks
        if (editor.LoadCommand.ExecutionTask is { } loading)
            await loading;

        if (result.BlockId is { } blockId)
            editor.FocusBlock(blockId);
    }
}
