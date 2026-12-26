using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Models;
using NetNote.Core.Services;
using NetNote.Dialogs;

namespace NetNote.ViewModels;

/// <summary>
/// The page tree in the sidebar: top-level pages, the current selection,
/// and the actions on pages (create, rename, delete, move, trash).
/// </summary>
public partial class SidebarViewModel : ViewModelBase, IPageDropHandler
{
    private readonly PageService _pages;
    private readonly IDialogService _dialogs;
    private readonly ExportService _export;
    private readonly TemplateService _templates;
    private readonly ImportService _import;

    public SidebarViewModel(
        PageService pages, ExportService export, TemplateService templates, ImportService import, IDialogService dialogs)
    {
        _import = import;
        _pages = pages;
        _export = export;
        _templates = templates;
        _dialogs = dialogs;
        Trash = new TrashViewModel(pages, dialogs, this);
    }

    public ObservableCollection<PageNodeViewModel> RootPages { get; } = [];

    public TrashViewModel Trash { get; }

    /// <summary>
    /// Saves the open page's pending edits (set by the main window). Copying or exporting reads pages from
    /// the database, where the last half second of typing may not be yet.
    /// </summary>
    public Func<Task> SaveOpenPageAsync { get; set; } = () => Task.CompletedTask;

    /// <summary>A page in the tree was clicked (even the selected one): the main area should show it.</summary>
    public event Action? PageClicked;

    public void OnPageClicked() => PageClicked?.Invoke();

    /// <summary>Makes a page a project (set by the main window, which also updates the open page).</summary>
    public Func<Guid, Task> MakeProjectAsync { get; set; } = _ => Task.CompletedTask;

    /// <summary>The page menu's "Make it a project".</summary>
    [RelayCommand(CanExecute = nameof(HasPageSelected))]
    private Task MakeProject() => MakeProjectAsync(SelectedPage!.Id);

    /// <summary>Favorite pages, shown above the tree. Separate nodes from the tree's (no children).</summary>
    public ObservableCollection<PageNodeViewModel> Favorites { get; } = [];

    [ObservableProperty] public partial bool HasFavorites { get; private set; }

    // The selected page is the one the editor can change (icon, title, favorite): watch it to refresh Favorites
    private PageNodeViewModel? _watchedPage;

    /// <summary>Raised after a new page is created and selected (the editor then puts the cursor in its title).</summary>
    public event Action<PageNodeViewModel>? PageCreated;

    // When the selection changes, commands that depend on it re-check whether they can run
    // (the menu item gets enabled/disabled automatically)
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateSubpageCommand), nameof(RenamePageCommand), nameof(DeletePageCommand))]
    [NotifyCanExecuteChangedFor(nameof(MovePageUpCommand), nameof(MovePageDownCommand), nameof(ExportPageCommand))]
    [NotifyCanExecuteChangedFor(nameof(DuplicatePageCommand), nameof(SaveAsTemplateCommand))]
    public partial PageNodeViewModel? SelectedPage { get; set; }

    private bool HasPageSelected => SelectedPage is { IsPlaceholder: false };

    [RelayCommand]
    private async Task LoadAsync()
    {
        var nodes = await PageNodeViewModel.LoadNodesAsync(_pages, parent: null);

        RootPages.Clear();
        foreach (var node in nodes)
            RootPages.Add(node);

        await LoadFavoritesAsync();
        await LoadTemplatesAsync();
    }

    // ---------- Import ----------

    /// <summary>Imports a folder of Markdown files as a new top-level page with subpages, then shows it.</summary>
    [RelayCommand]
    private async Task ImportAsync()
    {
        var folder = await _dialogs.PickFolderAsync("Import Markdown: choose a folder");
        if (folder is null)
            return;

        var root = await Task.Run(() => _import.ImportFolderAsync(folder));
        await ShowRestoredPageAsync(root.Id);
        if (SelectedPage is { } node && node.Id == root.Id)
            node.IsExpanded = true;
    }

    /// <summary>Imports a Notion export (.zip, "Markdown &amp; CSV") as a new top-level page, then shows it.</summary>
    [RelayCommand]
    private async Task ImportNotionAsync()
    {
        var zip = await _dialogs.PickFileAsync("Import from Notion: choose the exported .zip", "Notion export", "*.zip");
        if (zip is null)
            return;

        var root = await Task.Run(() => _import.ImportNotionZipAsync(zip));
        await ShowRestoredPageAsync(root.Id);
        if (SelectedPage is { } node && node.Id == root.Id)
            node.IsExpanded = true;
    }

    // ---------- Templates, duplicates ----------

    /// <summary>The templates, for the "New page from template" list.</summary>
    public ObservableCollection<TemplateItemViewModel> Templates { get; } = [];

    [ObservableProperty] public partial bool HasTemplates { get; private set; }

    [RelayCommand]
    private async Task LoadTemplatesAsync()
    {
        var templates = await Task.Run(() => _templates.GetTemplatesAsync());
        Templates.Clear();
        foreach (var template in templates)
            Templates.Add(new TemplateItemViewModel(template, this));
        HasTemplates = Templates.Count > 0;
    }

    /// <summary>A new top-level page from a template, then opened with its title ready to edit.</summary>
    internal async Task CreateFromTemplateAsync(Page template)
    {
        var page = await Task.Run(() => _templates.CreateFromTemplateAsync(template.Id, parentId: null));
        await ShowNewPageAsync(page);
    }

    [RelayCommand(CanExecute = nameof(HasPageSelected))]
    private async Task DuplicatePageAsync()
    {
        await SaveOpenPageAsync();
        var page = await Task.Run(() => _templates.DuplicateAsync(SelectedPage!.Id));
        await ShowNewPageAsync(page);
    }

    [RelayCommand(CanExecute = nameof(HasPageSelected))]
    private async Task SaveAsTemplateAsync()
    {
        await SaveOpenPageAsync();
        var template = await Task.Run(() => _templates.SaveAsTemplateAsync(SelectedPage!.Id));
        await LoadTemplatesAsync();
        await ShowNewPageAsync(template); // open it: the copy is what gets edited as the template
    }

    // A page made by copying: reload the tree (its parent may not have been loaded), show it, focus its title
    private async Task ShowNewPageAsync(Page page)
    {
        await ShowRestoredPageAsync(page.Id);
        if (SelectedPage is { } node && node.Id == page.Id)
            PageCreated?.Invoke(node);
    }

    // ---------- Favorites, daily note ----------

    [RelayCommand]
    private async Task LoadFavoritesAsync()
    {
        var favorites = await Task.Run(() => _pages.GetFavoritesAsync());

        Favorites.Clear();
        foreach (var page in favorites)
            Favorites.Add(new PageNodeViewModel(_pages, page, parent: null, hasChildren: false));
        HasFavorites = Favorites.Count > 0;
    }

    [RelayCommand]
    private Task OpenFavoriteAsync(PageNodeViewModel favorite) => RevealAsync(favorite.Id);

    partial void OnSelectedPageChanged(PageNodeViewModel? value)
    {
        if (_watchedPage is not null)
            _watchedPage.PropertyChanged -= OnWatchedPageChanged;
        _watchedPage = value;
        if (_watchedPage is not null)
            _watchedPage.PropertyChanged += OnWatchedPageChanged;
    }

    private void OnWatchedPageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        var page = (PageNodeViewModel)sender!;
        if (e.PropertyName == nameof(PageNodeViewModel.IsFavorite)
            || (page.IsFavorite && e.PropertyName is nameof(PageNodeViewModel.Icon) or nameof(PageNodeViewModel.Title)))
            LoadFavoritesCommand.Execute(null);
    }

    /// <summary>Ctrl+D: today's page in the Journal (created if needed).</summary>
    [RelayCommand]
    private async Task OpenTodayAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var page = await Task.Run(() => _pages.GetOrCreateDailyNoteAsync(today));

        // A page that was just created isn't in the loaded tree yet: reload it, then show the page
        if (!await RevealAsync(page.Id))
            await ShowRestoredPageAsync(page.Id);
    }

    // ---------- Create / rename / delete ----------

    [RelayCommand]
    private async Task CreatePageAsync()
    {
        // No title: the service gives the page its default title
        var page = await Task.Run(() => _pages.CreateAsync(title: null, parentId: null));
        if (page is null)
            return;

        // New pages get the last sort key, so they go at the end
        var node = new PageNodeViewModel(_pages, page, parent: null, hasChildren: false);
        RootPages.Add(node);
        SelectedPage = node;
        PageCreated?.Invoke(node); // the editor takes over: cursor in the title
    }

    [RelayCommand(CanExecute = nameof(HasPageSelected))]
    private async Task CreateSubpageAsync()
    {
        var parent = SelectedPage!;

        var page = await Task.Run(() => _pages.CreateAsync(title: null, parentId: parent.Id));
        if (page is null)
            return;

        var node = await parent.AddCreatedChildAsync(page);
        SelectedPage = node;
        PageCreated?.Invoke(node);
    }

    [RelayCommand(CanExecute = nameof(HasPageSelected))]
    private void RenamePage() => SelectedPage!.BeginRename();

    [RelayCommand(CanExecute = nameof(HasPageSelected))]
    private async Task DeletePageAsync()
    {
        var node = SelectedPage!;

        // The Del key would also reach the tree while typing in the rename box
        if (node.IsEditing)
            return;

        var message = node.Children.Count > 0
            ? $"Move \"{node.Title}\" and its subpages to the trash?"
            : $"Move \"{node.Title}\" to the trash?";

        if (!await _dialogs.ConfirmAsync("Delete page", message, "Delete"))
            return;

        await Task.Run(() => _pages.DeleteAsync(node.Id));

        // Remove the node (and with it, its whole subtree) from the list it lives in
        SiblingsOf(node).Remove(node);

        if (SelectedPage == node)
            SelectedPage = null;
    }

    /// <summary>Exports the selected page and its subpages as Markdown.</summary>
    [RelayCommand(CanExecute = nameof(HasPageSelected))]
    private async Task ExportPageAsync()
    {
        await SaveOpenPageAsync();
        await ExportFlow.RunAsync(_export, _dialogs, SelectedPage!.Id);
    }

    // ---------- Move ----------

    [RelayCommand(CanExecute = nameof(HasPageSelected))]
    private Task MovePageUpAsync() => MoveAmongSiblingsAsync(SelectedPage!, -1);

    [RelayCommand(CanExecute = nameof(HasPageSelected))]
    private Task MovePageDownAsync() => MoveAmongSiblingsAsync(SelectedPage!, +1);

    private async Task MoveAmongSiblingsAsync(PageNodeViewModel node, int direction)
    {
        var siblings = SiblingsOf(node);
        var index = siblings.IndexOf(node);
        var target = index + direction;
        if (target < 0 || target >= siblings.Count)
            return;

        // Where it goes, expressed as "after which sibling" (null = first)
        Guid? afterId = direction < 0
            ? target > 0 ? siblings[target - 1].Id : null
            : siblings[target].Id;

        await Task.Run(() => _pages.MoveAsync(node.Id, node.Parent?.Id, afterId));
        siblings.Move(index, target);
        SelectedPage = node;
    }

    // Drag and drop (see PageDragDrop): dropping a page on another makes it that page's last subpage;
    // dropping it on the empty area of the tree moves it to the top level.

    public bool CanDrop(PageNodeViewModel dragged, PageNodeViewModel? target)
    {
        if (dragged.IsPlaceholder || target is { IsPlaceholder: true } || target == dragged.Parent)
            return false; // nothing to do: already there

        // Not into itself or one of its own subpages (the service checks this too)
        for (var node = target; node is not null; node = node.Parent)
            if (node == dragged)
                return false;

        return true;
    }

    public void Drop(PageNodeViewModel dragged, PageNodeViewModel? target) =>
        MovePageIntoCommand.Execute(new PageDrop(dragged, target));

    public sealed record PageDrop(PageNodeViewModel Page, PageNodeViewModel? NewParent);

    [RelayCommand]
    private async Task MovePageIntoAsync(PageDrop drop)
    {
        var (node, newParent) = drop;

        // Load the new parent's children first, so the moved page can be added after the last one
        if (newParent is not null)
            await newParent.EnsureChildrenLoadedAsync();

        var newSiblings = newParent?.Children ?? RootPages;
        var last = newSiblings.LastOrDefault(n => !n.IsPlaceholder && n != node);

        var moved = await Task.Run(() => _pages.MoveAsync(node.Id, newParent?.Id, last?.Id));

        // A tree node knows its parent, so the moved page gets a new node under the new parent
        var hadChildren = node.Children.Count > 0;
        SiblingsOf(node).Remove(node);
        var newNode = new PageNodeViewModel(_pages, moved, newParent, hadChildren);
        newSiblings.Add(newNode);

        if (newParent is not null)
            newParent.IsExpanded = true;
        SelectedPage = newNode;
    }

    private ObservableCollection<PageNodeViewModel> SiblingsOf(PageNodeViewModel node) =>
        node.Parent?.Children ?? RootPages;

    // ---------- Reveal (search, trash) ----------

    /// <summary>
    /// Expands the tree down to a page and selects it (its ancestors may not be loaded yet).
    /// Returns false if the page isn't in the tree (e.g. it was deleted).
    /// </summary>
    public async Task<bool> RevealAsync(Guid pageId)
    {
        var path = await Task.Run(() => _pages.GetPathAsync(pageId));

        IList<PageNodeViewModel> level = RootPages;
        PageNodeViewModel? node = null;
        foreach (var id in path)
        {
            if (node is not null)
            {
                await node.EnsureChildrenLoadedAsync();
                node.IsExpanded = true;
                level = node.Children;
            }

            node = level.FirstOrDefault(n => n.Id == id);
            if (node is null)
                return false;
        }

        SelectedPage = node;
        return node is not null;
    }

    /// <summary>After a restore: reload the tree (the page may come back anywhere) and show the page.</summary>
    internal async Task ShowRestoredPageAsync(Guid pageId)
    {
        await LoadCommand.ExecuteAsync(null);
        await RevealAsync(pageId);
    }
}

/// <summary>A template in the "New page from template" list.</summary>
public partial class TemplateItemViewModel(Page template, SidebarViewModel sidebar) : ViewModelBase
{
    public string Title => template.Title;
    public string? Icon => template.Icon;
    public bool HasIcon => template.Icon is not null;

    [RelayCommand]
    private Task ChooseAsync() => sidebar.CreateFromTemplateAsync(template);
}
