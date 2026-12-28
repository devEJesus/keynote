using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Models;
using NetNote.Core.Services;
using NetNote.Dialogs;
using NetNote.Settings;

namespace NetNote.ViewModels;

/// <summary>
/// ViewModel for the main window. Owns the sidebar and the search box, and opens an editor
/// for whichever page is selected in the sidebar.
/// </summary>
public enum MainView { Page, Tasks, Projects, Settings }

public partial class MainViewModel : ViewModelBase
{
    private readonly BlockService _blocks;
    private readonly PageService _pages;
    private readonly IDialogService _dialogs;
    private readonly IClipboardService _clipboard;
    private readonly HistoryService _pageHistory;
    private readonly TimeService _time;
    private readonly TaskService _tasks;
    private readonly ProjectService _projects;

    /// <summary>The tasks view (Ctrl+T): every to-do, by due date.</summary>
    public TasksViewModel Tasks { get; }

    /// <summary>What fills the main area: the open page, or one of the views.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTasks), nameof(ShowsProjects), nameof(ShowsSettings), nameof(ShowsEditor), nameof(ShowsNothing))]
    public partial MainView View { get; private set; }

    public bool ShowsTasks => View == MainView.Tasks;
    public bool ShowsProjects => View == MainView.Projects;
    public bool ShowsSettings => View == MainView.Settings;

    /// <summary>The projects view (Ctrl+P): every project and where it stands.</summary>
    public ProjectsViewModel Projects { get; }

    public bool ShowsEditor => Editor is not null && View == MainView.Page;
    public bool ShowsNothing => Editor is null && View == MainView.Page;

    /// <summary>What to show at startup (from the settings).</summary>
    public StartView StartWith { get; set; } = StartView.LastPage;

    [RelayCommand]
    private void ShowSettings()
    {
        _ = FlushAsync();
        Settings.Refresh();
        View = MainView.Settings;
    }

    [RelayCommand]
    private async Task ShowTasksAsync()
    {
        View = MainView.Tasks;
        await Tasks.LoadCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private async Task ShowProjectsAsync()
    {
        View = MainView.Projects;
        await FlushAsync(); // what was just typed in the open page counts
        await Projects.LoadCommand.ExecuteAsync(null);
    }

    /// <summary>Makes a page a project; the open page's strip and the projects view show it.</summary>
    private async Task MakeProjectAsync(Guid pageId)
    {
        await Task.Run(() => _projects.MarkAsync(pageId));
        if (Editor?.Page.Id == pageId)
            await Editor.ReloadProjectAsync();
        if (ShowsProjects)
            await Projects.LoadCommand.ExecuteAsync(null);
    }

    // "New project" in the projects view: a new page, already a project, with the cursor in its title
    private async Task CreateProjectAsync()
    {
        await Sidebar.CreatePageCommand.ExecuteAsync(null);
        if (Sidebar.SelectedPage is { } page)
            await MakeProjectAsync(page.Id);
    }

    // A project clicked in the projects view: its page
    private async Task OpenProjectAsync(Guid pageId)
    {
        View = MainView.Page;
        await OpenPageAsync(pageId);
    }

    // A task clicked in the tasks view or a Journal day: its page, at that to-do
    private async Task OpenTaskAsync(TaskItem task)
    {
        View = MainView.Page;
        await OpenSearchResultAsync(new SearchResult(task.Block.PageId, task.Block.Id, task.PageTitle, ""));
    }

    /// <summary>New versions: checked at startup, "Restart to update" when one is ready.</summary>
    public UpdatesViewModel Updates { get; }

    /// <summary>The time tracker: the running timer and the weekly report.</summary>
    public TimeTrackerViewModel Timer { get; }
    private readonly NavigationHistory _history = new();

    // Most recently opened pages, newest first (shown in Ctrl+K before anything is typed)
    private const int MaxRecentPages = 8;
    private readonly List<PageNodeViewModel> _recentPages = [];

    // True while Back/Forward selects a page: that selection must not be recorded as a new visit
    private bool _navigating;

    public SidebarViewModel Sidebar { get; }
    public SearchViewModel Search { get; }
    public SettingsViewModel Settings { get; }

    /// <summary>A note was added to a page from outside (quick capture): if that page is open, it shows it.</summary>
    public async Task ShowCapturedNoteAsync(Page page)
    {
        if (Editor is not { } editor || editor.Page.Id != page.Id)
            return;

        await editor.FlushAsync(); // what is being typed there is saved first, then the page is read again
        await editor.LoadCommand.ExecuteAsync(null);
    }
    public ShortcutsViewModel Shortcuts { get; } = new();

    /// <summary>Editor for the selected page; null when nothing is selected.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsEditor), nameof(ShowsNothing))]
    public partial PageEditorViewModel? Editor { get; set; }

    public MainViewModel(
        SidebarViewModel sidebar, SettingsViewModel settings, BlockService blocks, PageService pages, SearchService search,
        IDialogService dialogs, IClipboardService clipboard,
        HistoryService history, TimeService time, TimeTrackerViewModel timer, TaskService tasks, ProjectService projects,
        UpdatesViewModel updates)
    {
        _projects = projects;
        Projects = new ProjectsViewModel(projects) { OpenProjectAsync = OpenProjectAsync, CreateProjectAsync = CreateProjectAsync };
        _blocks = blocks;
        _pages = pages;
        _dialogs = dialogs;
        _clipboard = clipboard;
        _pageHistory = history;
        _time = time;
        _tasks = tasks;
        Updates = updates;
        Updates.SaveAllAsync = FlushAsync;
        Tasks = new TasksViewModel(tasks, blocks) { OpenTaskAsync = OpenTaskAsync };
        Timer = timer;
        Timer.OpenPageAsync = OpenPageAsync;
        Sidebar = sidebar;
        Sidebar.SaveOpenPageAsync = FlushAsync;
        Sidebar.MakeProjectAsync = MakeProjectAsync;
        Sidebar.PageClicked += () => View = MainView.Page;
        Settings = settings;
        Settings.SaveOpenPageAsync = FlushAsync;
        Search = new SearchViewModel(search, OpenSearchResultAsync, GetRecentPages);

        // React to selection changes in the sidebar
        Sidebar.PropertyChanged += OnSidebarPropertyChanged;

        // A new page: its editor is already open (it was just selected); put the cursor in the title
        Sidebar.PageCreated += _ => Editor?.StartWriting();
    }

    /// <summary>The page that's open, if any (remembered for the next start).</summary>
    public Guid? CurrentPageId => Editor?.Page.Id;

    /// <summary>Loads the page tree, then reopens the page that was open last time (if it still exists).</summary>
    /// <remarks>A command, not a plain method, so that a failure reaches the app's error handler.</remarks>
    [RelayCommand]
    private async Task StartAsync(Guid? lastPageId)
    {
        await Sidebar.LoadCommand.ExecuteAsync(null);
        await Timer.LoadCommand.ExecuteAsync(null); // a timer left running keeps running
        _ = Updates.CheckCommand.ExecuteAsync(false); // in the background: the app is usable meanwhile
        switch (StartWith)
        {
            case StartView.Today:
                await Sidebar.OpenTodayCommand.ExecuteAsync(null);
                break;
            case StartView.Projects:
                if (lastPageId is { } last)
                    await Sidebar.RevealAsync(last); // Back goes to it
                await ShowProjectsAsync();
                break;
            default:
                if (lastPageId is { } id)
                    await Sidebar.RevealAsync(id);
                break;
        }
    }

    /// <summary>Saves pending edits of the open page. Called before the app closes.</summary>
    public Task FlushAsync() => Editor?.FlushAsync() ?? Task.CompletedTask;

    private void OnSidebarPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SidebarViewModel.SelectedPage))
            return;

        View = MainView.Page;

        var previousId = Editor?.Page.Id;
        if (Editor is { } previous)
        {
            // Save what was typed in the page we're leaving (its autosave would also do it, a bit later)
            _ = previous.FlushAsync();
            previous.Close();
        }

        Editor = Sidebar.SelectedPage is { IsPlaceholder: false } page
            ? new PageEditorViewModel(_blocks, _pages, _pageHistory, _time, _tasks, _projects, Timer, _dialogs, _clipboard, page,
                OpenPageAsync, OpenTaskAsync)
            : null;

        Editor?.LoadCommand.Execute(null);

        if (Editor is not null)
            RememberRecent(Editor.Page);

        if (!_navigating && previousId is { } from && Editor?.Page.Id is { } to && from != to)
        {
            _history.Visit(from);
            UpdateNavigationCommands();
        }
    }

    // ---------- Recent pages ----------

    private void RememberRecent(PageNodeViewModel page)
    {
        _recentPages.RemoveAll(p => p.Id == page.Id); // move to the front instead of listing it twice
        _recentPages.Insert(0, page);
        if (_recentPages.Count > MaxRecentPages)
            _recentPages.RemoveAt(_recentPages.Count - 1);
    }

    // The open page isn't listed: you're already on it. Titles are read now, so renames show up.
    private IEnumerable<SearchResult> GetRecentPages() =>
        _recentPages
            .Where(page => page.Id != CurrentPageId)
            .Select(page => new SearchResult(page.Id, null, page.Title, ""));

    // ---------- Back / Forward ----------

    private bool CanGoBack => _history.CanGoBack;
    private bool CanGoForward => _history.CanGoForward;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private Task GoBackAsync() => NavigateAsync(_history.TakeBack, _history.RememberForward);

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private Task GoForwardAsync() => NavigateAsync(_history.TakeForward, _history.RememberBack);

    private async Task NavigateAsync(Func<Guid?> take, Action<Guid> rememberCurrent)
    {
        var current = Editor?.Page.Id;

        _navigating = true;
        try
        {
            // Skip entries that can't be shown any more (deleted pages, or the page that's already open)
            while (take() is { } target)
            {
                if (target == current || !await Sidebar.RevealAsync(target))
                    continue;

                if (current is { } id)
                    rememberCurrent(id);
                return;
            }
        }
        finally
        {
            _navigating = false;
            UpdateNavigationCommands();
        }
    }

    private void UpdateNavigationCommands()
    {
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();
    }

    /// <summary>A page in the top bar's path was clicked.</summary>
    [RelayCommand]
    private Task OpenPageNodeAsync(PageNodeViewModel page) => OpenPageAsync(page.Id);

    // A link to another page was clicked
    private Task OpenPageAsync(Guid pageId)
    {
        View = MainView.Page; // also when it's the page already open, behind a view
        return Sidebar.RevealAsync(pageId);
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
