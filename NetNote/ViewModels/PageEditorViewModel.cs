using NetNote.Core.Formatting;
using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Enums;
using NetNote.Core.Models;
using NetNote.Core.Services;
using NetNote.Dialogs;

namespace NetNote.ViewModels;

/// <summary>
/// The content area for one page: its title and its blocks.
/// A new instance is created each time a different page is selected.
/// Handles the keys that change the list of blocks: Enter, Backspace at the start, arrows between blocks.
/// </summary>
public partial class PageEditorViewModel : ViewModelBase, IBlockDropHandler, IBlockSelectionHandler
{
    private static readonly TimeSpan TitleSaveDelay = TimeSpan.FromMilliseconds(500);

    // Same value as FocusRequest.SelectAll in the view: "focus and select all the text"
    private const int SelectAllCaret = -1;

    private readonly BlockService _blocks;
    private readonly PageService _pages;
    private readonly bool _initialized;

    // Title saving: debounced like block text, one save at a time
    private readonly SemaphoreSlim _titleSaveLock = new(1, 1);
    private CancellationTokenSource? _pendingTitleSave;
    private bool _titleHasUnsavedChanges;

    // True while Title and Page.Title are being copied into each other (stops them echoing back and forth)
    private bool _syncingTitle;

    // True while a split/merge/convert is being saved: further structural keys are ignored meanwhile,
    // so two quick Enters can't interleave and leave the list out of order
    private bool _busy;

    /// <summary>For blocks that need to ask the user something (e.g. picking an image).</summary>
    internal IDialogService Dialogs { get; }

    /// <summary>The page's tree node: shared with the sidebar, so a rename shows up here too.</summary>
    public PageNodeViewModel Page { get; }

    public BlockList Blocks { get; } = [];

    /// <summary>True when the page has no blocks yet; the view shows a hint.</summary>
    public bool IsEmpty => Blocks.Count == 0;

    /// <summary>The editable page title. Typing updates the sidebar right away and saves shortly after.</summary>
    [ObservableProperty] public partial string Title { get; set; }

    /// <summary>Set to focus the title (see FocusRequest).</summary>
    [ObservableProperty] public partial int? TitleFocusCaret { get; set; }

    // ---------- Cover ----------

    private IReadOnlyList<CoverChoiceViewModel>? _coverChoices;

    /// <summary>The gradients to choose from (built when the picker is first opened).</summary>
    public IReadOnlyList<CoverChoiceViewModel> CoverChoices =>
        _coverChoices ??= Core.Models.Covers.Presets.Select(p => new CoverChoiceViewModel(p, Page)).ToList();

    /// <summary>A picture from a file as the cover. The file is copied (and reduced) into the app's own storage.</summary>
    [RelayCommand]
    private async Task ChooseCoverImageAsync()
    {
        var path = await Dialogs.PickImageAsync();
        if (path is null)
            return; // cancelled

        var saved = await Task.Run(() => _pages.SetCoverImageAsync(Page.Id, path));
        Page.Cover = saved.Cover;
    }

    /// <summary>Keys in the title box: Enter / Down go to the first block.</summary>
    public IBlockKeyHandler TitleKeys { get; }

    private readonly Func<Guid, Task> _openPage;
    private readonly HistoryService _pageHistory;
    private readonly TimeService _time;
    private readonly TaskService _tasks;

    /// <summary>For copying and pasting blocks.</summary>
    internal IClipboardService Clipboard { get; }

    public PageEditorViewModel(
        BlockService blocks, PageService pages, HistoryService pageHistory, TimeService time, TaskService tasks,
        ProjectService projects, TimeTrackerViewModel timer, IDialogService dialogs, IClipboardService clipboard,
        PageNodeViewModel page, Func<Guid, Task> openPage, Func<TaskItem, Task> openTask)
    {
        _projects = projects;
        _tasks = tasks;
        _openTask = openTask;
        _time = time;
        Timer = timer;
        Timer.Changed += OnTimerChanged;
        Timer.PropertyChanged += OnTimerPropertyChanged;
        _pageHistory = pageHistory;
        Clipboard = clipboard;
        _blocks = blocks;
        _pages = pages;
        _openPage = openPage;
        Dialogs = dialogs;
        Page = page;
        Title = page.Title;
        TitleKeys = new TitleKeyHandler(this);
        Find = new FindViewModel(this);

        Blocks.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsEmpty));
            RenumberLists(); // inserting or removing a block can change list numbers below it
            UpdateVisibility();
        };

        // A rename from the sidebar shows up in the title
        Page.PropertyChanged += OnPagePropertyChanged;
        _initialized = true;
    }

    /// <summary>
    /// Stops listening to the page node. The node lives on in the sidebar; without this,
    /// every editor ever opened would stay in memory through its event subscription.
    /// </summary>
    public void Close()
    {
        Page.PropertyChanged -= OnPagePropertyChanged;
        Timer.Changed -= OnTimerChanged;
        Timer.PropertyChanged -= OnTimerPropertyChanged;
        _closed = true;
        _projectRefresh?.Cancel(); // no recount for a page that's no longer open
    }

    private bool _closed;

    // ---------- A Journal day: the tasks due that day ----------

    private readonly Func<TaskItem, Task> _openTask;

    public ObservableCollection<TaskItemViewModel> DueThisDay { get; } = [];

    [ObservableProperty] public partial bool HasDueThisDay { get; private set; }

    private async Task LoadDueThisDayAsync()
    {
        DueThisDay.Clear();
        // A Journal day page is titled with its date ("2026-12-23") inside the Journal page
        if (Page.Parent?.Title == PageService.JournalTitle && Core.Formatting.DueDates.FromStorage(Page.Title) is { } day)
        {
            var today = DateOnly.FromDateTime(DateTime.Now);
            foreach (var task in await Task.Run(() => _tasks.GetDueOnAsync(day)))
                DueThisDay.Add(new TaskItemViewModel(task, _blocks, today, _openTask));
        }

        HasDueThisDay = DueThisDay.Count > 0;
    }

    // ---------- Time tracking ----------

    /// <summary>The page's parents, top-level first (the top bar shows them: Work › Projects › this page).</summary>
    public IReadOnlyList<PageNodeViewModel> Breadcrumb
    {
        get
        {
            var parents = new List<PageNodeViewModel>();
            for (var node = Page.Parent; node is not null; node = node.Parent)
                parents.Insert(0, node);
            return parents;
        }
    }

    /// <summary>How many of the page's parents the top bar names; the ones above them are behind a "..." (there is room for little).</summary>
    public const int VisibleCrumbs = 2;

    /// <summary>The parents the top bar shows: the nearest ones.</summary>
    public IReadOnlyList<PageNodeViewModel> VisibleBreadcrumb => Breadcrumb.Skip(Math.Max(0, Breadcrumb.Count - VisibleCrumbs)).ToList();

    /// <summary>The farther parents, top-level first, listed by the "..." button.</summary>
    public IReadOnlyList<PageNodeViewModel> HiddenBreadcrumb => Breadcrumb.Take(Math.Max(0, Breadcrumb.Count - VisibleCrumbs)).ToList();

    public bool HasHiddenBreadcrumb => Breadcrumb.Count > VisibleCrumbs;

    // ---------- Project ----------

    private readonly ProjectService _projects;

    /// <summary>The page's project strip (status, progress, time, deadline); null when the page isn't a project.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProject), nameof(ProjectMenuText))]
    public partial ProjectStripViewModel? Project { get; private set; }

    public bool IsProject => Project is not null;

    /// <summary>The "more" menu's item: make the page a project, or stop it being one.</summary>
    public string ProjectMenuText => IsProject ? "Remove from projects" : "Make it a project";

    [RelayCommand]
    private async Task ToggleProjectAsync()
    {
        if (Project is { } strip)
        {
            await Task.Run(() => _projects.UnmarkAsync(strip.Project));
            Project = null;
            return;
        }

        var project = await Task.Run(() => _projects.MarkAsync(Page.Id));
        Project = new ProjectStripViewModel(_projects, project, RefreshProjectAsync);
        await RefreshProjectAsync();
    }

    /// <summary>Reads the page's project again (it was made one from elsewhere: the sidebar, the projects view).</summary>
    public Task ReloadProjectAsync() => LoadProjectAsync();

    private async Task LoadProjectAsync()
    {
        var project = await Task.Run(() => _projects.GetAsync(Page.Id));
        Project = project is null ? null : new ProjectStripViewModel(_projects, project, RefreshProjectAsync);
        await RefreshProjectAsync();
    }

    // Edits come in bursts (and some save after they're recorded): count again once they've settled
    private const int ProjectRefreshDelayMs = 400;
    private CancellationTokenSource? _projectRefresh;

    private void ScheduleProjectRefresh()
    {
        if (Project is null)
            return;

        _projectRefresh?.Cancel();
        var cts = _projectRefresh = new CancellationTokenSource();
        _ = RefreshAfterDelayAsync(cts.Token);

        async Task RefreshAfterDelayAsync(CancellationToken ct)
        {
            try
            {
                await Task.Delay(ProjectRefreshDelayMs, ct);
                await FlushAsync(); // the text of a new to-do counts too
                await RefreshProjectAsync();
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    /// <summary>The project's numbers again (a to-do ticked, time logged...). Nothing when the page isn't one.</summary>
    public async Task RefreshProjectAsync()
    {
        if (Project is not { } strip || _closed)
            return;

        var today = DateOnly.FromDateTime(DateTime.Now);
        var summary = await Task.Run(() => _projects.SummarizeAsync(strip.Project, Page.Title, Page.Icon, today));
        if (Project == strip)
            strip.Show(summary);
    }

    /// <summary>The window's time tracker (one timer at a time, for any page).</summary>
    public TimeTrackerViewModel Timer { get; }

    /// <summary>True while the timer is counting on this page.</summary>
    public bool IsTimerHere => Timer.IsRunning && Timer.RunningPageId == Page.Id;

    /// <summary>The timer is on this page but paused.</summary>
    public bool IsTimerPausedHere => Timer.IsPaused && Timer.RunningPageId == Page.Id;

    /// <summary>The timer is on this page (counting or paused): the top bar shows its time, pause and stop.</summary>
    public bool HasTimerHere => IsTimerHere || IsTimerPausedHere;

    public bool NoTimerHere => !HasTimerHere;

    /// <summary>What Start does here: starting on another page stops the timer that runs there.</summary>
    public string StartTimerTip => Timer.HasTimer && Timer.RunningPageId != Page.Id
        ? $"Start here (stops the timer on “{Timer.RunningTitle}”)"
        : "Start the timer";

    /// <summary>"Total 3h 20m": time on this page and its subpages; empty when there's none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeButtonText))]
    public partial string TimeTotal { get; private set; } = "";

    /// <summary>The button that opens the page's time entries: its total, or "Log time" before there is any.</summary>
    public string TimeButtonText => TimeTotal.Length > 0 ? TimeTotal : "Log time";

    public ObservableCollection<TimeEntryViewModel> TimeEntries { get; } = [];

    [ObservableProperty] public partial bool HasTimeEntries { get; private set; }

    /// <summary>"Log time": how long ("1h 30m", "45m"...) and which day.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LogTimeCommand))]
    public partial string LogDuration { get; set; } = "";

    [ObservableProperty] public partial DateTime? LogDate { get; set; } = DateTime.Today;

    [RelayCommand]
    private async Task LoadTimeEntriesAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var entries = await Task.Run(() => _time.GetEntriesAsync(Page.Id));
        TimeEntries.Clear();
        foreach (var entry in entries)
            TimeEntries.Add(new TimeEntryViewModel(entry, _time, now, TimeEntriesChangedAsync));
        HasTimeEntries = TimeEntries.Count > 0;
    }

    private bool CanLogTime => TimeService.ParseDuration(LogDuration) is not null;

    /// <summary>
    /// Adds time worked without the timer. Today: it ends now. Another day: from 09:00 (only the length matters
    /// for totals and reports).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanLogTime))]
    private async Task LogTimeAsync()
    {
        var duration = TimeService.ParseDuration(LogDuration)!.Value;
        var day = LogDate?.Date ?? DateTime.Today;
        var end = day == DateTime.Today ? DateTimeOffset.Now : new DateTimeOffset(day.AddHours(9)) + duration;
        await Task.Run(() => _time.AddEntryAsync(Page.Id, end - duration, end));

        LogDuration = "";
        await TimeEntriesChangedAsync();
    }

    private async Task TimeEntriesChangedAsync()
    {
        await LoadTimeEntriesAsync();
        await LoadTimeAsync();
        await RefreshProjectAsync();
    }

    // Total of the finished entries; the running one (if it's this page's) is added live
    private TimeSpan _finishedTime;

    [RelayCommand]
    private Task StartTimerAsync() => Timer.StartCommand.ExecuteAsync(Page);

    private async Task LoadTimeAsync()
    {
        var total = await Task.Run(() => _time.GetTotalAsync(Page.Id));
        _finishedTime = total - (IsTimerHere ? Timer.RunningFor : TimeSpan.Zero);
        ShowTimeTotal();
    }

    private void ShowTimeTotal()
    {
        var total = _finishedTime + (IsTimerHere ? Timer.RunningFor : TimeSpan.Zero);
        TimeTotal = total > TimeSpan.Zero ? $"Total {TimeService.Format(total)}" : "";
    }

    private void TimerStateChanged()
    {
        OnPropertyChanged(nameof(IsTimerHere));
        OnPropertyChanged(nameof(IsTimerPausedHere));
        OnPropertyChanged(nameof(HasTimerHere));
        OnPropertyChanged(nameof(NoTimerHere));
        OnPropertyChanged(nameof(StartTimerTip));
    }

    private void OnTimerChanged()
    {
        TimerStateChanged();
        _ = LoadTimeAsync();
        _ = RefreshProjectAsync();
    }

    private void OnTimerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TimeTrackerViewModel.RunningPageId) or nameof(TimeTrackerViewModel.State)
            or nameof(TimeTrackerViewModel.RunningTitle))
            TimerStateChanged();
        else if (e.PropertyName == nameof(TimeTrackerViewModel.Elapsed) && IsTimerHere)
            ShowTimeTotal();
    }

    /// <summary>For a new page: focus the title with its text selected, so typing replaces it.</summary>
    public void StartWriting() => TitleFocusCaret = SelectAllCaret;

    /// <summary>Focuses a block (e.g. a search hit), with the caret at its start.</summary>
    public void FocusBlock(Guid blockId)
    {
        if (Blocks.FirstOrDefault(b => b.Id == blockId) is { HasText: true } block)
            block.RequestFocus(0);
    }

    // ---------- Title ----------

    private void OnPagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PageNodeViewModel.Title) || _syncingTitle)
            return;

        _syncingTitle = true;
        Title = Page.Title;
        _syncingTitle = false;
    }

    partial void OnTitleChanged(string value)
    {
        if (!_initialized || _syncingTitle)
            return;

        // Show it in the sidebar while typing
        _syncingTitle = true;
        Page.Title = value;
        _syncingTitle = false;

        _titleHasUnsavedChanges = true;
        _pendingTitleSave?.Cancel();
        _pendingTitleSave = new CancellationTokenSource();
        SaveTitleLater(_pendingTitleSave.Token);
    }

    // async void: nothing awaits it; errors reach the app's error handler (see BlockViewModel.SaveLater)
    private async void SaveTitleLater(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TitleSaveDelay, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await SaveTitleAsync(applySavedTitle: false);
    }

    /// <summary>
    /// Saves the title if it changed. With <paramref name="applySavedTitle"/>, the title shown is replaced by the
    /// saved one (the service trims it, and gives an empty title the default). That's only done when the user
    /// leaves the title (Enter, focus lost), never while typing: it would remove a space they just typed.
    /// </summary>
    private async Task SaveTitleAsync(bool applySavedTitle)
    {
        await _titleSaveLock.WaitAsync();
        try
        {
            if (!_titleHasUnsavedChanges)
                return;

            _titleHasUnsavedChanges = false;
            var title = Title;
            var saved = await Task.Run(() => _pages.RenameAsync(Page.Id, title));

            if (applySavedTitle && Title == title && saved.Title != title)
                Title = saved.Title; // saved again by OnTitleChanged: a no-op for the service
        }
        finally
        {
            _titleSaveLock.Release();
        }
    }

    /// <summary>Leaving the title: save now and show the saved (normalized) title.</summary>
    [RelayCommand]
    private Task CommitTitleAsync()
    {
        _pendingTitleSave?.Cancel();
        return SaveTitleAsync(applySavedTitle: true);
    }

    /// <summary>Enter or Down in the title: continue in the first block (creating one on an empty page).</summary>
    [RelayCommand]
    private async Task GoToFirstBlockAsync()
    {
        await CommitTitleAsync();

        if (!FocusNeighbor(-1, step: +1, caret: 0))
            await AddBlockAsync();
    }

    private sealed class TitleKeyHandler(PageEditorViewModel editor) : IBlockKeyHandler
    {
        public bool OnKey(BlockKey key, BlockCaret caret)
        {
            if (key == BlockKey.Enter || (key == BlockKey.Down && caret.OnLastLine))
            {
                editor.GoToFirstBlockCommand.Execute(null);
                return true;
            }

            return false;
        }

        public void OnFocusLost() => editor.CommitTitleCommand.Execute(null);
    }

    /// <summary>
    /// Numbers each run of consecutive numbered-list blocks 1, 2, 3..., per nesting level:
    /// nested blocks in between don't break their parent's numbering.
    /// Numbers aren't stored: they follow from the order, so moving or deleting items can't leave gaps.
    /// </summary>
    internal void RenumberLists()
    {
        var numbers = new List<int>(); // the running number at each depth
        foreach (var block in Blocks)
        {
            // Back at a shallower level: the deeper lists ended
            if (numbers.Count > block.Depth + 1)
                numbers.RemoveRange(block.Depth + 1, numbers.Count - block.Depth - 1);
            while (numbers.Count <= block.Depth)
                numbers.Add(0);

            numbers[block.Depth] = block.IsNumbered ? numbers[block.Depth] + 1 : 0;
            if (block.IsNumbered)
                block.ListNumber = numbers[block.Depth];
        }
    }

    /// <summary>Saves the title's and every block's pending edits right away (app closing, page switch).</summary>
    public Task FlushAsync()
    {
        _pendingTitleSave?.Cancel();
        return Task.WhenAll(Blocks.Select(block => block.FlushAsync()).Append(SaveTitleAsync(applySavedTitle: false)));
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        var pageBlocks = await Task.Run(() => _blocks.GetByPageAsync(Page.Id));

        // All at once: one notification for the whole page (see BlockList)
        Blocks.ResetTo(BlockTree.Flatten(pageBlocks)
            .Select(item => new BlockViewModel(_blocks, this, item.Block) { Depth = item.Depth }));

        Timer.SetRunningTitle(Page.Id, Page.Title);
        await LoadDueThisDayAsync();
        await LoadTimeAsync();
        await LoadProjectAsync();

        var backlinks = await Task.Run(() => _pages.GetBacklinksAsync(Page.Id));
        Backlinks.Clear();
        foreach (var linking in backlinks)
            Backlinks.Add(new BacklinkViewModel(linking, this));
        HasBacklinks = Backlinks.Count > 0;
        BacklinksLabel = $"Linked from {Backlinks.Count} page{(Backlinks.Count == 1 ? "" : "s")}";
        IsBacklinksOpen = false; // a page linked from many others (a project) doesn't end in a long list
    }

    // ---------- Page history ----------

    /// <summary>Earlier versions of the page (the History menu), newest first.</summary>
    public ObservableCollection<VersionViewModel> Versions { get; } = [];

    [ObservableProperty] public partial bool HasVersions { get; private set; }

    [RelayCommand]
    private async Task LoadVersionsAsync()
    {
        await FlushAsync(); // the latest edits count as the current version
        var versions = await Task.Run(() => _pageHistory.GetVersionsAsync(Page.Id));

        Versions.Clear();
        foreach (var version in versions)
            Versions.Add(new VersionViewModel(version, this));
        HasVersions = Versions.Count > 0;
    }

    internal async Task RestoreVersionAsync(Core.Services.PageVersion version)
    {
        var when = version.At.ToLocalTime().ToString("MMM d, HH:mm");
        if (!await Dialogs.ConfirmAsync("Restore version",
                $"Put this page back the way it was on {when}? The current version stays in the history.", "Restore"))
            return;

        await FlushAsync();
        await Task.Run(() => _pageHistory.RestoreAsync(Page.Id, version.At));

        // Undo steps refer to the page as it was before: they don't apply any more
        _typingBlock = null;
        _history.Clear();

        var page = await Task.Run(() => _pages.GetByIdAsync(Page.Id));
        Page.Title = page.Title;
        Page.Icon = page.Icon;
        await LoadCommand.ExecuteAsync(null);
    }

    // ---------- Links between pages ----------

    /// <summary>The pages that link to this one ("Linked from" at the bottom of the page).</summary>
    public ObservableCollection<BacklinkViewModel> Backlinks { get; } = [];

    [ObservableProperty] public partial bool HasBacklinks { get; private set; }

    /// <summary>"Linked from 3 pages": the list below it opens on a click.</summary>
    [ObservableProperty] public partial string BacklinksLabel { get; private set; } = "";

    [ObservableProperty] public partial bool IsBacklinksOpen { get; set; }

    [RelayCommand]
    private void ToggleBacklinks() => IsBacklinksOpen = !IsBacklinksOpen;

    /// <summary>Shows another page (a link was clicked).</summary>
    internal Task OpenPageAsync(Guid pageId) => _openPage(pageId);

    /// <summary>A linked page's hover card: its title, icon and the start of its text.</summary>
    internal async Task<PagePreview?> PreviewPageAsync(Guid pageId)
    {
        var page = await Task.Run(() => _pages.GetByIdAsync(pageId));
        if (page is null || page.IsDeleted)
            return null;

        var blocks = await Task.Run(() => _blocks.GetByPageAsync(pageId));
        var lines = blocks
            .Where(b => b.Type is not (BlockType.Table or BlockType.Image or BlockType.Divider or BlockType.Code))
            .Select(b => InlineMarkdown.ToPlainText(b.Content).Trim())
            .Where(text => text.Length > 0)
            .Take(3);
        var snippet = string.Join("\n", lines);
        return new PagePreview(page.Title, page.Icon, snippet.Length > 0 ? snippet : "Empty page");
    }

    /// <summary>A new subpage of this page (from the "[[" / "@" picker), added to the sidebar under it.</summary>
    internal async Task<Core.Models.Page?> CreateSubpageAsync(string title)
    {
        var page = await Task.Run(() => _pages.CreateAsync(title, Page.Id));
        if (page is not null)
            await Page.AddCreatedChildAsync(page);
        return page;
    }

    /// <summary>Pages for the "[[" picker.</summary>
    internal Task<IReadOnlyList<Core.Models.Page>> FindPagesAsync(string text) =>
        Task.Run(() => _pages.SearchTitlesAsync(text));

    /// <summary>
    /// Brings the list in line with the saved tree after blocks changed parent or order:
    /// the same ViewModels are reordered and get their new depth (none are recreated,
    /// so focus, pending saves and undo steps that refer to them keep working).
    /// </summary>
    private async Task<IReadOnlyList<BlockPosition>> SyncOrderAsync()
    {
        var positions = await Task.Run(() => _blocks.GetPositionsAsync(Page.Id));
        var byId = Blocks.ToDictionary(b => b.Id);

        // The order the list should have; blocks without a ViewModel here (none, normally) are skipped
        var target = new List<BlockViewModel>(Blocks.Count);
        foreach (var (position, depth) in BlockTree.Flatten(positions))
        {
            if (!byId.TryGetValue(position.Id, out var viewModel))
                continue;

            viewModel.Depth = depth;
            viewModel.ParentId = position.ParentBlockId;
            target.Add(viewModel);
        }

        // Move only what's out of place. Everything before i is already right, so the block that belongs
        // at i is somewhere after it: a short search, instead of IndexOf over the whole list for every block.
        for (var i = 0; i < target.Count; i++)
        {
            if (Blocks[i] == target[i])
                continue;

            var j = i + 1;
            while (Blocks[j] != target[i])
                j++;
            Blocks.Move(j, i);
        }

        RenumberLists(); // depths changed, which Move alone doesn't report
        UpdateVisibility();
        return positions;
    }

    [RelayCommand]
    private async Task AddBlockAsync()
    {
        var block = await Task.Run(() => _blocks.CreateAsync(Page.Id, BlockType.Paragraph));

        Insert(new BlockViewModel(_blocks, this, block), Blocks.Count, focus: true); // start typing right away
    }

    // ---------- Keys ----------

    /// <summary>Called by a block for keys it doesn't handle itself. Returns true if handled.</summary>
    internal bool OnBlockKey(BlockViewModel block, BlockKey key, BlockCaret caret)
    {
        var index = Blocks.IndexOf(block);

        switch (key)
        {
            case BlockKey.Enter when block.IsCode:
                return false; // inside code, Enter is a line break (the TextBox inserts it)

            case BlockKey.Enter:
                if (!_busy)
                    SplitBlockCommand.Execute(new BlockSplit(block, caret.Index));
                return true; // never insert a line break (that's Shift+Enter)

            case BlockKey.Backspace when caret.Index == 0 && !caret.HasSelection:
                if (_busy)
                    return true;

                // At the start of a heading or todo: first turn it back into plain text (like Notion)
                if (block.Type != BlockType.Paragraph)
                {
                    ConvertToParagraphCommand.Execute(block);
                    return true;
                }

                // Nested: first move it out one level (Backspace again then joins it with the block above)
                if (block.Depth > 0)
                {
                    OutdentCommand.Execute(new BlockNesting(block, caret.Index));
                    return true;
                }

                if (index == 0)
                    return false;

                var previous = Blocks[index - 1];

                // Right after a divider: remove the divider (images are only removed with their x button)
                if (previous.IsDivider)
                {
                    DeleteBlockCommand.Execute(previous);
                    return true;
                }

                // Joining a block that has nested blocks would leave them without a parent: do nothing
                if (!previous.HasText || HasChildren(block))
                    return true;

                // At the start of a paragraph: join it with the block above
                MergeIntoPreviousCommand.Execute(block);
                return true;

            case BlockKey.Up when caret.OnFirstLine:
                if (!FocusNeighbor(index, step: -1, caret: int.MaxValue))
                    TitleFocusCaret = int.MaxValue; // nothing above: go up into the title
                return true;

            case BlockKey.Down when caret.OnLastLine:
                return FocusNeighbor(index, step: +1, caret: 0);

            // Handled even when there's nothing to undo: the TextBox's own undo would get out of step with the page
            case BlockKey.Undo:
                if (!_busy)
                    UndoCommand.Execute(null);
                return true;

            case BlockKey.Redo:
                if (!_busy)
                    RedoCommand.Execute(null);
                return true;

            case BlockKey.MoveUp or BlockKey.MoveDown:
                if (!_busy)
                    MoveBlockCommand.Execute(new BlockMove(block, key == BlockKey.MoveUp ? -1 : +1, caret.Index));
                return true;

            case BlockKey.Indent when block.IsCode:
                return false; // inside code, Tab types a tab

            // Handled even when it can't indent: otherwise Tab would move the focus out of the page
            case BlockKey.Indent:
                if (!_busy && CanIndent(block))
                    IndentCommand.Execute(new BlockNesting(block, caret.Index));
                return true;

            case BlockKey.Outdent:
                if (!_busy && block.Depth > 0)
                    OutdentCommand.Execute(new BlockNesting(block, caret.Index));
                return true;

            default:
                return false;
        }
    }

    // Focuses the nearest block with text above (-1) or below (+1); dividers and images have no text to focus
    private bool FocusNeighbor(int index, int step, int caret)
    {
        for (var i = index + step; i >= 0 && i < Blocks.Count; i += step)
        {
            if (!Blocks[i].HasText || Blocks[i].IsHidden)
                continue;

            Blocks[i].RequestFocus(caret);
            return true;
        }

        return false;
    }

    // ---------- The tree, as seen in the flat list ----------
    // Blocks are shown in document order with a depth; a block's nested blocks are the ones right
    // after it that are deeper than it.

    private static bool IsCollapsedToggle(BlockViewModel block) => block.IsToggle && block.IsCollapsed;

    // Where a block created "below" this one goes in the list: after a collapsed toggle's hidden blocks
    private int IndexBelow(BlockViewModel block) =>
        Blocks.IndexOf(block) + (IsCollapsedToggle(block) ? Subtree(block).Count : 1);

    /// <summary>Hides the blocks inside collapsed toggles (and shows the rest).</summary>
    internal void UpdateVisibility()
    {
        int? hiddenBelowDepth = null; // set while inside a collapsed toggle: deeper blocks are hidden
        foreach (var block in Blocks)
        {
            if (hiddenBelowDepth is { } depth && block.Depth > depth)
            {
                block.IsHidden = true;
                continue;
            }

            block.IsHidden = false;
            hiddenBelowDepth = IsCollapsedToggle(block) ? block.Depth : null;
        }
    }

    /// <summary>Expands the toggles a block is hidden in (e.g. to show a find match).</summary>
    internal async Task RevealAsync(BlockViewModel block)
    {
        if (!block.IsHidden)
            return; // nothing to open

        var byId = Blocks.ToDictionary(b => b.Id);
        for (var parentId = block.ParentId; parentId is { } id && byId.TryGetValue(id, out var parent); parentId = parent.ParentId)
        {
            if (IsCollapsedToggle(parent))
                await parent.ToggleCollapsedCommand.ExecuteAsync(null);
        }
    }

    // ---------- Paste ----------

    /// <summary>Saves Markdown blocks right below a block (after what's nested in it), as one undo step.</summary>
    internal Task PasteBlocksAsync(BlockViewModel block, IReadOnlyList<Core.Import.ParsedBlock> parsed) => RunBusyAsync(async () =>
    {
        EndTyping();

        // Copied blocks link their images by local path (see CopySelectedAsync); other links can't be stored
        static string? LocalFile(string link) =>
            Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.IsFile ? uri.LocalPath
            : Path.IsPathFullyQualified(link) ? link
            : null;

        var saved = await Task.Run(() => _blocks.InsertParsedAsync(Page.Id, block.Id, parsed, LocalFile));
        var created = saved.Select(b => new BlockViewModel(_blocks, this, b)).ToList();
        foreach (var viewModel in created)
            Blocks.Add(viewModel); // SyncOrderAsync puts them in place, nested as saved
        await SyncOrderAsync();

        RecordRemovable(created.Where(b => created.All(other => other.Id != b.ParentId)).ToList());
        created[^1].RequestFocus();
    });

    /// <summary>An image from the clipboard: a new image block right below.</summary>
    internal Task PasteImageAsync(BlockViewModel block, string file, bool deleteFile) => RunBusyAsync(async () =>
    {
        try
        {
            var newBlock = await CreateBelowAsync(block, BlockType.Image);
            var index = IndexBelow(block);
            newBlock.Apply(await Task.Run(() => _blocks.SetImageAsync(newBlock.Id, file)));
            Insert(newBlock, index, focus: false);
        }
        finally
        {
            if (deleteFile)
                File.Delete(file);
        }
    });

    /// <summary>
    /// Records blocks that were just added (each with what's nested in it) as one undo step:
    /// undo deletes them, redo brings them back.
    /// </summary>
    private void RecordRemovable(IReadOnlyList<BlockViewModel> roots)
    {
        var restore = roots.Select(r =>
        {
            var subtree = Subtree(r);
            return (Blocks: subtree, Index: Blocks.IndexOf(r), States: subtree.Select(b => b.CaptureState()).ToList());
        }).ToList();

        Record(
            undo: async () =>
            {
                foreach (var root in roots.Reverse())
                    await RemoveAsync(root);
            },
            redo: async () =>
            {
                foreach (var (subtree, index, states) in restore)
                    await RestoreAsync(subtree, index, states);
            });
    }

    // ---------- Selecting several blocks ----------
    // Esc in a block, Shift+Up/Down past its first/last line, or Shift+click start a selection of whole
    // blocks. The keyboard focus then moves to the block list itself, whose key bindings act on the selection.

    private BlockViewModel? _anchor;        // where the selection started
    private BlockViewModel? _active;        // the end that moves with Shift+arrows
    private BlockViewModel? _focusedBlock;  // the last block typed in (the start for Shift+click)

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearSelectionCommand), nameof(DeleteSelectedCommand), nameof(CopySelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(CutSelectedCommand), nameof(IndentSelectedCommand), nameof(OutdentSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveSelectionCommand), nameof(ExtendSelectionCommand), nameof(EditSelectedCommand))]
    public partial bool HasSelection { get; private set; }

    /// <summary>Set to give the block list the keyboard focus (see FocusRequest.Now).</summary>
    [ObservableProperty] public partial bool FocusBlockList { get; set; }

    internal void OnBlockFocused(BlockViewModel block)
    {
        if (_split?.To == block)
            _split = null; // the keys reach the new block now
        _focusedBlock = block;
        ClearSelection(); // typing in a block ends a block selection
    }

    internal void SelectBlock(BlockViewModel block) => Select(block, block);

    internal void StartSelection(BlockViewModel block, int direction)
    {
        var next = Neighbor(block, direction);
        Select(block, next ?? block);
    }

    void IBlockSelectionHandler.SelectTo(BlockViewModel block) => Select(_anchor ?? _focusedBlock ?? block, block);

    private void Select(BlockViewModel anchor, BlockViewModel active)
    {
        EndTyping();
        _anchor = anchor;
        _active = active;
        HighlightSelection();
        FocusBlockList = true;
    }

    // The selected range, from top to bottom, including everything nested in its blocks
    private List<BlockViewModel> SelectedBlocks()
    {
        if (_anchor is null || _active is null || !Blocks.Contains(_anchor) || !Blocks.Contains(_active))
            return [];

        var first = Math.Min(Blocks.IndexOf(_anchor), Blocks.IndexOf(_active));
        var last = Math.Max(Blocks.IndexOf(_anchor), Blocks.IndexOf(_active));
        last = Math.Max(last, Blocks.IndexOf(Subtree(Blocks[last])[^1]));
        return Blocks.Skip(first).Take(last - first + 1).ToList();
    }

    // The selected blocks that aren't nested in another selected block (deleting those takes the rest along)
    private List<BlockViewModel> SelectedRoots()
    {
        var selected = SelectedBlocks();
        var ids = selected.Select(b => b.Id).ToHashSet();
        return selected.Where(b => b.ParentId is not { } parentId || !ids.Contains(parentId)).ToList();
    }

    private void HighlightSelection()
    {
        var selected = SelectedBlocks().ToHashSet();
        foreach (var block in Blocks)
            block.IsSelected = selected.Contains(block);
        HasSelection = selected.Count > 0;
    }

    private BlockViewModel? Neighbor(BlockViewModel block, int direction)
    {
        for (var i = Blocks.IndexOf(block) + direction; i >= 0 && i < Blocks.Count; i += direction)
        {
            if (!Blocks[i].IsHidden)
                return Blocks[i];
        }

        return null;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ClearSelection()
    {
        _anchor = _active = null;
        HighlightSelection();
    }

    /// <summary>Up/Down: select the block above/below instead.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void MoveSelection(int direction)
    {
        if (Neighbor(_active!, direction) is { } next)
            Select(next, next);
    }

    /// <summary>Shift+Up/Down: grow or shrink the selection.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ExtendSelection(int direction)
    {
        if (Neighbor(_active!, direction) is { } next)
            Select(_anchor!, next);
    }

    /// <summary>Enter: back to typing in the selected block.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void EditSelected()
    {
        var block = _active!;
        ClearSelection();
        if (block.HasText)
            block.RequestFocus();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task DeleteSelectedAsync() => RunBusyAsync(async () =>
    {
        var roots = SelectedRoots();
        var above = Neighbor(roots[0], -1);
        ClearSelection();

        // Bottom to top, so the indexes kept for undo stay right
        var removed = new List<(List<BlockViewModel> Blocks, int Index, List<BlockViewModel.State> States)>();
        foreach (var root in Enumerable.Reverse(roots))
        {
            var subtree = Subtree(root);
            removed.Add((subtree, Blocks.IndexOf(root), subtree.Select(b => b.CaptureState()).ToList()));
            await RemoveAsync(root);
        }

        Record(
            undo: async () =>
            {
                foreach (var (subtree, index, states) in Enumerable.Reverse(removed))
                    await RestoreAsync(subtree, index, states);
            },
            redo: async () =>
            {
                foreach (var root in Enumerable.Reverse(roots))
                    await RemoveAsync(root);
            });

        above?.RequestFocus();
    });

    /// <summary>Ctrl+C: the selected blocks as Markdown (pasting them back into NetNote recreates them).</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task CopySelectedAsync()
    {
        var selected = SelectedBlocks();
        await Task.WhenAll(selected.Select(b => b.FlushAsync())); // the last edits may not be saved yet

        var ids = selected.Select(b => b.Id).ToHashSet();
        var saved = await Task.Run(() => _blocks.GetByPageAsync(Page.Id));
        var markdown = Core.Export.MarkdownWriter.WriteBlocks(
            saved.Where(b => ids.Contains(b.Id)).ToList(),
            source => new Uri(_blocks.GetFilePath(source)).AbsoluteUri);
        await Clipboard.SetTextAsync(markdown);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task CutSelectedAsync()
    {
        await CopySelectedAsync();
        await DeleteSelectedAsync();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task IndentSelectedAsync() => NestSelectedAsync(_blocks.IndentAsync);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task OutdentSelectedAsync() => NestSelectedAsync(_blocks.OutdentAsync);

    // Indents/outdents each top-most selected block, top to bottom, as one undo step; the selection stays
    private Task NestSelectedAsync(Func<Guid, CancellationToken, Task<Block>> nest)
    {
        var roots = SelectedRoots();
        return RunBusyAsync(() => RearrangeAsync(async () =>
        {
            foreach (var root in roots)
            {
                try
                {
                    await nest(root.Id, CancellationToken.None);
                }
                catch (InvalidOperationException)
                {
                    // This one can't go further (first in its list, or already at the top level): skip it
                }
            }
        }, focus: null, caret: 0));
    }

    // ---------- Typing during Enter ----------
    // Enter saves the new block, then moves the caret into it. Keys pressed meanwhile (a fast typist doesn't
    // wait) still go to the old block. They belong at the start of the new block, so they're moved there.

    private sealed record PendingSplit(BlockViewModel From, string Prefix, BlockViewModel? To = null, int Moved = 0);

    private PendingSplit? _split;

    /// <summary>
    /// Called when a block's text changes by typing. Returns true if the text was moved to the block that
    /// Enter just created (the change then counts as typing there, not here).
    /// </summary>
    internal bool RedirectTyping(BlockViewModel block)
    {
        if (_split is not { } split || split.From != block)
            return false;

        if (!block.Content.StartsWith(split.Prefix, StringComparison.Ordinal) || block.Content.Length == split.Prefix.Length)
        {
            if (block.Content.Length < split.Prefix.Length)
                _split = null; // the user edits the old block (e.g. Backspace): leave it alone
            return false;
        }

        if (split.To is not { } target)
            return true; // the new block isn't there yet: the text waits in the old block until it is

        var typed = block.Content[split.Prefix.Length..];
        block.SetContent(split.Prefix);
        target.SetContent(target.Content.Insert(Math.Min(split.Moved, target.Content.Length), typed));
        _split = split with { Moved = split.Moved + typed.Length };
        target.RequestFocus(_split.Moved);
        return true;
    }

    // ---------- Find in page ----------

    /// <summary>The Ctrl+F bar.</summary>
    public FindViewModel Find { get; }

    /// <summary>Set to scroll a block into view (by index); the view resets it to null.</summary>
    [ObservableProperty] public partial int? ScrollRequest { get; set; }

    internal void ScrollTo(BlockViewModel block)
    {
        var index = Blocks.IndexOf(block);
        if (index >= 0)
            ScrollRequest = index;
    }

    private bool HasChildren(BlockViewModel block)
    {
        var index = Blocks.IndexOf(block);
        return index + 1 < Blocks.Count && Blocks[index + 1].Depth > block.Depth;
    }

    /// <summary>The block and everything nested in it, in order.</summary>
    private List<BlockViewModel> Subtree(BlockViewModel block)
    {
        var index = Blocks.IndexOf(block);
        var subtree = new List<BlockViewModel> { block };
        for (var i = index + 1; i < Blocks.Count && Blocks[i].Depth > block.Depth; i++)
            subtree.Add(Blocks[i]);
        return subtree;
    }

    /// <summary>The blocks at the same level under the same parent, in order (the block included).</summary>
    private List<BlockViewModel> Siblings(BlockViewModel block) =>
        Blocks.Where(b => b.ParentId == block.ParentId).ToList();

    // Tab needs a block above at the same level to nest under
    private bool CanIndent(BlockViewModel block) => Siblings(block).IndexOf(block) > 0;

    // ---------- Structural edits ----------
    // Each edit records how to undo and redo it. Undo/redo replay these same methods; the history
    // ignores what they record meanwhile (see UndoHistory.IsReplaying).

    public sealed record BlockSplit(BlockViewModel Block, int CaretIndex);
    public sealed record BlockMove(BlockViewModel Block, int Direction, int CaretIndex);
    public sealed record BlockDrop(BlockViewModel Block, int InsertIndex);
    public sealed record BlockNesting(BlockViewModel Block, int CaretIndex);

    // Runs a structural edit with further structural keys blocked until it's saved (see _busy)
    private async Task RunBusyAsync(Func<Task> edit)
    {
        _busy = true;
        try
        {
            await edit();
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>
    /// Runs a change to where blocks sit (nesting, order) and records it for undo. Which blocks a change
    /// touches depends on the case (an outdent adopts the following siblings), so the positions of all
    /// blocks are compared before and after; undo and redo put the ones that differ back.
    /// </summary>
    private async Task RearrangeAsync(Func<Task> change, BlockViewModel? focus, int caret)
    {
        EndTyping();
        var before = Positions(await Task.Run(() => _blocks.GetPositionsAsync(Page.Id)));

        await Task.Run(change);
        var after = Positions(await SyncOrderAsync());
        focus?.RequestFocus(caret); // its control may have been recreated: focus it again

        var undo = before.Values.Where(p => after.TryGetValue(p.Id, out var now) && now != p).ToList();
        var redo = after.Values.Where(p => before.TryGetValue(p.Id, out var then) && then != p).ToList();
        if (undo.Count == 0)
            return;

        Record(() => SetPositionsAsync(undo, focus, caret), () => SetPositionsAsync(redo, focus, caret));
    }

    private async Task SetPositionsAsync(IReadOnlyList<BlockPosition> positions, BlockViewModel? focus, int caret)
    {
        await Task.Run(() => _blocks.SetPositionsAsync(positions));
        await SyncOrderAsync();
        focus?.RequestFocus(caret);
    }

    private static Dictionary<Guid, BlockPosition> Positions(IEnumerable<BlockPosition> positions) =>
        positions.ToDictionary(p => p.Id);

    /// <summary>Tab: nest the block under the one above it.</summary>
    [RelayCommand]
    private Task IndentAsync(BlockNesting nesting) => RunBusyAsync(() =>
        RearrangeAsync(() => _blocks.IndentAsync(nesting.Block.Id), nesting.Block, nesting.CaretIndex));

    /// <summary>Shift+Tab (or Backspace at the start of a nested block): one level out.</summary>
    [RelayCommand]
    private Task OutdentAsync(BlockNesting nesting) => RunBusyAsync(() =>
        RearrangeAsync(() => _blocks.OutdentAsync(nesting.Block.Id), nesting.Block, nesting.CaretIndex));

    /// <summary>Alt+Up / Alt+Down: swap the block with its neighbour at the same level.</summary>
    [RelayCommand]
    private Task MoveBlockAsync(BlockMove move)
    {
        var siblings = Siblings(move.Block);
        var index = siblings.IndexOf(move.Block);
        var target = index + move.Direction;
        if (target < 0 || target >= siblings.Count)
            return Task.CompletedTask;

        // Where it goes, expressed as "after which sibling" (null = first)
        Guid? afterId = move.Direction < 0
            ? target > 0 ? siblings[target - 1].Id : null
            : siblings[target].Id;

        return RunBusyAsync(() => RearrangeAsync(
            () => _blocks.MoveAfterAsync(move.Block.Id, afterId), move.Block, move.CaretIndex));
    }

    // Dragging a block by its handle (see BlockDragDrop)
    bool IBlockDropHandler.CanDrop(BlockViewModel dragged, int insertIndex)
    {
        var index = Blocks.IndexOf(dragged);
        if (_busy || index < 0)
            return false;

        // Not into its own subtree, and not the gaps right around it (it would stay where it is)
        var subtreeEnd = index + Subtree(dragged).Count;
        return insertIndex < index || insertIndex > subtreeEnd;
    }

    void IBlockDropHandler.Drop(BlockViewModel dragged, int insertIndex) =>
        DropBlockCommand.Execute(new BlockDrop(dragged, insertIndex));

    /// <summary>
    /// A drop lands in the gap before the block at <see cref="BlockDrop.InsertIndex"/>:
    /// the dragged block becomes that block's sibling, right before it (or the last top-level block).
    /// </summary>
    [RelayCommand]
    private Task DropBlockAsync(BlockDrop drop)
    {
        var dragged = drop.Block;
        Guid? parentId = null;
        Guid? afterId;

        if (drop.InsertIndex < Blocks.Count)
        {
            var before = Blocks[drop.InsertIndex];
            parentId = before.ParentId;
            var siblings = Siblings(before).Where(b => b != dragged).ToList();
            var position = siblings.IndexOf(before);
            afterId = position > 0 ? siblings[position - 1].Id : null;
        }
        else
        {
            afterId = Blocks.LastOrDefault(b => b.ParentId is null && b != dragged)?.Id;
        }

        return RunBusyAsync(() => RearrangeAsync(
            () => _blocks.MoveAsync(dragged.Id, parentId, afterId), dragged, int.MaxValue));
    }

    /// <summary>Enter: the text after the caret moves into a new block below.</summary>
    [RelayCommand]
    private Task SplitBlockAsync(BlockSplit split) => RunBusyAsync(async () =>
    {
        var block = split.Block;
        EndTyping();

        // Enter on an empty list item ends the list: it becomes plain text instead of adding another item
        if (block.IsListItem && block.Content.Length == 0)
        {
            await ConvertToParagraphCoreAsync(block);
            return;
        }

        var before = block.Content;
        var caret = Math.Clamp(split.CaretIndex, 0, before.Length);

        // Lists continue; after a heading, quote or anything else you write normal text
        var newType = block.IsListItem ? block.Type : BlockType.Paragraph;

        // The old block keeps the text before the caret right away. Until the new block has the focus,
        // anything typed lands in the old block; RedirectTyping moves it to the new one (see there).
        block.SetContent(before[..caret]); // saved by the block's autosave
        _split = new PendingSplit(block, before[..caret]);

        var newBlock = await CreateBelowAsync(block, newType, before[caret..]);
        var newState = newBlock.CaptureState();
        Blocks.Insert(IndexBelow(block), newBlock);

        _split = _split with { To = newBlock };
        newBlock.RequestFocus(0);
        RedirectTyping(block); // what was typed while the new block was being saved

        Record(
            undo: async () =>
            {
                await RemoveAsync(newBlock);
                block.SetContent(before);
                block.RequestFocus(caret);
            },
            redo: async () =>
            {
                await RestoreAsync([newBlock], IndexBelow(block), [newState]);
                block.SetContent(before[..caret]);
                newBlock.RequestFocus(0);
            });
    });

    /// <summary>
    /// Saves a new block that shows right below <paramref name="block"/>: its first nested block if it
    /// has any (so it appears right under it), otherwise its next sibling.
    /// </summary>
    private async Task<BlockViewModel> CreateBelowAsync(BlockViewModel block, BlockType type, string content = "")
    {
        if (HasChildren(block) && !IsCollapsedToggle(block))
        {
            var child = await Task.Run(() => _blocks.InsertFirstChildAsync(block.Id, type, content));
            return new BlockViewModel(_blocks, this, child) { Depth = block.Depth + 1 };
        }

        var sibling = await Task.Run(() => _blocks.InsertAfterAsync(block.Id, type, content));
        return new BlockViewModel(_blocks, this, sibling) { Depth = block.Depth };
    }

    /// <summary>Backspace at the start of a paragraph: append its text to the block above and delete it.</summary>
    [RelayCommand]
    private Task MergeIntoPreviousAsync(BlockViewModel block) => RunBusyAsync(async () =>
    {
        EndTyping();
        var index = Blocks.IndexOf(block);
        var previous = Blocks[index - 1];
        var previousBefore = previous.Content;
        var state = block.CaptureState();

        // Its text moves to the previous block; RemoveAsync also drops this block's pending save
        await RemoveAsync(block);
        previous.SetContent(previousBefore + state.Content); // saved by the previous block's autosave
        previous.RequestFocus(previousBefore.Length);        // the caret goes where the two texts meet

        Record(
            undo: async () =>
            {
                previous.SetContent(previousBefore);
                await RestoreAsync([block], index, [state]);
                block.RequestFocus(0);
            },
            redo: async () =>
            {
                await RemoveAsync(block);
                previous.SetContent(previousBefore + state.Content);
                previous.RequestFocus(previousBefore.Length);
            });
    });

    /// <summary>A copy of a block (and what's nested in it) right below it, as one undo step.</summary>
    internal Task DuplicateBlockAsync(BlockViewModel block) => RunBusyAsync(async () =>
    {
        EndTyping();
        await block.FlushAsync(); // what was just typed is part of the copy

        var saved = await Task.Run(() => _blocks.DuplicateAsync(block.Id));
        var created = saved.Select(b => new BlockViewModel(_blocks, this, b)).ToList();
        foreach (var viewModel in created)
            Blocks.Add(viewModel); // SyncOrderAsync puts them in place, nested as saved
        await SyncOrderAsync();

        RecordRemovable(created.Where(b => created.All(other => other.Id != b.ParentId)).ToList());
        created[0].RequestFocus();
    });

    /// <summary>The "+" beside a block: an empty block below it, with "/" typed so the menu offers the types.</summary>
    internal Task AddBelowAsync(BlockViewModel block) => RunBusyAsync(async () =>
    {
        var newBlock = await CreateBelowAsync(block, BlockType.Paragraph);
        Insert(newBlock, IndexBelow(block), focus: true);
        newBlock.Content = "/"; // as if typed: opens the "/" menu
        newBlock.RequestFocus();
    });

    /// <summary>Adds an empty paragraph right below a block, by default with the cursor in it.</summary>
    internal async Task InsertParagraphAfterAsync(BlockViewModel block, bool focus = true)
    {
        var newBlock = await CreateBelowAsync(block, BlockType.Paragraph);
        Insert(newBlock, IndexBelow(block), focus);
    }

    // Shows a block that was just created, and records it (undo removes it again)
    private void Insert(BlockViewModel newBlock, int index, bool focus)
    {
        EndTyping();
        var state = newBlock.CaptureState();
        Blocks.Insert(index, newBlock);
        if (focus)
            newBlock.RequestFocus(0);

        Record(() => RemoveAsync(newBlock), () => RestoreAsync([newBlock], index, [state]));
    }

    /// <summary>Deletes a block and everything nested in it (soft delete) and removes them from the page.</summary>
    [RelayCommand]
    internal async Task DeleteBlockAsync(BlockViewModel block)
    {
        EndTyping();
        var index = Blocks.IndexOf(block);
        var removed = Subtree(block);
        var states = removed.Select(b => b.CaptureState()).ToList();

        await RemoveAsync(block);

        Record(() => RestoreAsync(removed, index, states), () => RemoveAsync(block));
    }

    // Deletes a block with its nested blocks, without recording anything (the callers record their own step)
    private async Task RemoveAsync(BlockViewModel block)
    {
        var removed = Subtree(block);
        foreach (var viewModel in removed)
            await viewModel.CancelSavesAsync(); // a late autosave would hit a deleted block

        await Task.Run(() => _blocks.DeleteAsync(block.Id)); // the service deletes the nested ones too
        foreach (var viewModel in removed)
            Blocks.Remove(viewModel);
    }

    /// <summary>
    /// Undo of a delete: the blocks come back with the same ids at their old place, then get the state
    /// they had when they were removed (their last text may not have been saved yet).
    /// </summary>
    /// <param name="blocks">The deleted block first, then what was nested in it, as they were shown.</param>
    private async Task RestoreAsync(
        IReadOnlyList<BlockViewModel> blocks, int index, IReadOnlyList<BlockViewModel.State> states)
    {
        await Task.Run(() => _blocks.RestoreAsync(blocks[0].Id)); // brings the nested ones back too

        for (var i = 0; i < blocks.Count; i++)
            Blocks.Insert(Math.Min(index + i, Blocks.Count), blocks[i]);
        for (var i = 0; i < blocks.Count; i++)
            await blocks[i].RestoreStateAsync(states[i]);

        await SyncOrderAsync(); // in case its old place had changed meanwhile
    }

    [RelayCommand]
    private Task ConvertToParagraphAsync(BlockViewModel block) => RunBusyAsync(() =>
    {
        EndTyping();
        return ConvertToParagraphCoreAsync(block);
    });

    private async Task ConvertToParagraphCoreAsync(BlockViewModel block)
    {
        var before = block.CaptureState();
        var updated = await Task.Run(() => _blocks.ChangeTypeAsync(block.Id, BlockType.Paragraph));
        block.Apply(updated);
        RecordStateChange(block, before, block.CaptureState());
    }

    // ---------- Undo / redo ----------

    // A pause in typing longer than this starts a new undo step, so Ctrl+Z doesn't remove one letter at a time
    private const long TypingPauseMs = 1000;

    private readonly UndoHistory _history = new();

    // Typing not yet recorded as an undo step: which block, its text before, when the last key came
    private BlockViewModel? _typingBlock;
    private string _typingBefore = "";
    private long _lastTypedAt;

    private void Record(Func<Task> undo, Func<Task> redo)
    {
        EndTyping();
        _history.Record(new UndoAction(undo, redo));
        ScheduleProjectRefresh(); // a to-do added, removed, ticked, dated...
    }

    /// <summary>A block's type or props changed (e.g. "/" menu, a Markdown shortcut, a checkbox).</summary>
    internal void RecordStateChange(BlockViewModel block, BlockViewModel.State before, BlockViewModel.State after) =>
        Record(
            async () =>
            {
                await block.RestoreStateAsync(before);
                block.RequestFocus(0);
            },
            async () =>
            {
                await block.RestoreStateAsync(after);
                block.RequestFocus(0);
            });

    /// <summary>The user typed in a block: joins the current typing step, or starts a new one.</summary>
    internal void OnTyped(BlockViewModel block, string before)
    {
        var now = Environment.TickCount64;
        if (_typingBlock != block || now - _lastTypedAt > TypingPauseMs)
        {
            EndTyping();
            _typingBlock = block;
            _typingBefore = before;
        }

        _lastTypedAt = now;
        _history.ClearRedo(); // new text: what was undone can't be redone on top of it
    }

    /// <summary>Records the typing so far as one undo step. Called before any other edit.</summary>
    internal void EndTyping()
    {
        if (_typingBlock is not { } block)
            return;

        _typingBlock = null;
        var before = _typingBefore;
        var after = block.Content;
        if (before == after)
            return;

        _history.Record(new UndoAction(
            () => SetTextAsync(block, before),
            () => SetTextAsync(block, after)));
    }

    /// <summary>A text change made by a command (e.g. Ctrl+B), recorded as its own undo step.</summary>
    internal void RecordTextChange(BlockViewModel block, string before, string after) =>
        Record(() => SetTextAsync(block, before), () => SetTextAsync(block, after));

    private static Task SetTextAsync(BlockViewModel block, string text)
    {
        block.SetContent(text);
        block.RequestFocus();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task UndoAsync() => RunBusyAsync(() =>
    {
        EndTyping(); // Ctrl+Z right after typing undoes that typing
        ScheduleProjectRefresh();
        return _history.UndoAsync();
    });

    [RelayCommand]
    private Task RedoAsync() => RunBusyAsync(() =>
    {
        EndTyping();
        ScheduleProjectRefresh();
        return _history.RedoAsync();
    });
}

/// <summary>A page in the "Linked from" list.</summary>
public partial class BacklinkViewModel(Core.Models.Page page, PageEditorViewModel editor) : ViewModelBase
{
    public string Title => page.Title;
    public string? Icon => page.Icon;
    public bool HasIcon => page.Icon is not null;

    [RelayCommand]
    private Task OpenAsync() => editor.OpenPageAsync(page.Id);
}

/// <summary>An entry of the History menu.</summary>
public partial class VersionViewModel(Core.Services.PageVersion version, PageEditorViewModel editor) : ViewModelBase
{
    public string Label { get; } =
        $"{version.At.ToLocalTime():MMM d, HH:mm}  ·  {version.Changes} change{(version.Changes == 1 ? "" : "s")}";

    [RelayCommand]
    private Task RestoreAsync() => editor.RestoreVersionAsync(version);
}
