using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Abstractions;
using NetNote.Core.Models;
using NetNote.Core.Services;
using NetNote.Dialogs;
using NetNote.Settings;

namespace NetNote.ViewModels;

public enum TimerState { Idle, Running, Paused }

/// <summary>
/// The time tracker, shared by the whole window: the timer (running, or paused), shown in the top bar and in the
/// sidebar, ticking every second; the note asked for when it stops; the questions about time you were away
/// (the computer slept, you were idle, the app was closed); and the weekly report.
/// <para>
/// A session is what you'd call one go at it: a start, pauses, a stop. Pausing ends the current time entry and
/// resuming starts a new one on the same page, so totals and reports need to know nothing about pauses.
/// </para>
/// </summary>
public partial class TimeTrackerViewModel(
    TimeService time, IClock clock, IDialogService dialogs, ISettingsStore settings, IIdleSource idle, PageService pages) : ViewModelBase
{
    /// <summary>More than this between two ticks and the computer was asleep (or the app was frozen).</summary>
    internal static readonly TimeSpan SleepGap = TimeSpan.FromMinutes(2);

    /// <summary>A timer found running at startup is asked about when the app was closed this long (or it ran this long).</summary>
    internal static readonly TimeSpan ClosedFor = TimeSpan.FromMinutes(30);
    internal static readonly TimeSpan LongTimer = TimeSpan.FromHours(8);

    private DateTimeOffset _runningSince;     // when the current time entry started
    private TimeSpan _sessionBase;            // the session's entries that already ended (before pauses)
    private List<Guid> _sessionEntries = [];  // all of the session's entries: the note goes on each
    private DateTimeOffset _lastTickAt;
    private DateTimeOffset? _awaySince;       // when the idle time that is going on began
    private bool _asking;                     // a question about away time is open
    private int _ticks;
    private CancellationTokenSource? _ticking;

    /// <summary>Opens a page (the sidebar shows it); set by the main window.</summary>
    public Func<Guid, Task> OpenPageAsync { get; set; } = _ => Task.CompletedTask;

    /// <summary>Raised after the timer started, paused, resumed or stopped (editors refresh their page's total).</summary>
    public event Action? Changed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning), nameof(IsPaused), nameof(HasTimer))]
    public partial TimerState State { get; private set; }

    /// <summary>The page the timer is on, running or paused.</summary>
    [ObservableProperty] public partial Guid? RunningPageId { get; private set; }

    /// <summary>Counting right now.</summary>
    public bool IsRunning => State == TimerState.Running;

    public bool IsPaused => State == TimerState.Paused;

    /// <summary>A timer is on (running or paused): the sidebar shows it.</summary>
    public bool HasTimer => State != TimerState.Idle;

    [ObservableProperty] public partial string RunningTitle { get; private set; } = "";

    /// <summary>The session so far, "0:12:34"; ticks every second while running, stands still while paused.</summary>
    [ObservableProperty] public partial string Elapsed { get; private set; } = "";

    /// <summary>The current time entry's length (what's not in the page's saved total yet).</summary>
    public TimeSpan RunningFor => IsRunning ? clock.UtcNow - _runningSince : TimeSpan.Zero;

    // ---------- Start, pause, stop ----------

    [RelayCommand]
    private async Task StartAsync(PageNodeViewModel page)
    {
        if (RunningPageId == page.Id)
        {
            if (IsPaused)
                await ResumeAsync();
            return;
        }

        CloseNotePrompt();
        var entry = await Task.Run(() => time.StartAsync(page.Id)); // a timer running elsewhere stops
        BeginSession(page.Id, page.Title, entry);
        Changed?.Invoke();
    }

    [RelayCommand]
    private async Task PauseAsync()
    {
        if (!IsRunning)
            return;

        var ended = await Task.Run(() => time.StopAsync());
        _sessionBase += ended?.Duration(clock.UtcNow) ?? TimeSpan.Zero;
        StopTicking();
        State = TimerState.Paused;
        ShowElapsed();
        Changed?.Invoke();
    }

    [RelayCommand]
    private async Task ResumeAsync()
    {
        if (!IsPaused || RunningPageId is not { } pageId)
            return;

        var entry = await Task.Run(() => time.StartAsync(pageId));
        _sessionEntries.Add(entry.Id);
        ShowRunning(pageId, RunningTitle, entry.StartedAt);
        Changed?.Invoke();
    }

    [RelayCommand]
    private Task PauseOrResumeAsync() => IsPaused ? ResumeAsync() : PauseAsync();

    [RelayCommand]
    private async Task StopAsync()
    {
        if (!HasTimer)
            return;

        var ended = IsRunning ? await Task.Run(() => time.StopAsync()) : null;
        await EndSessionAsync(_sessionBase + (ended?.Duration(clock.UtcNow) ?? TimeSpan.Zero));
    }

    [RelayCommand]
    private Task OpenRunningPageAsync() => RunningPageId is { } id ? OpenPageAsync(id) : Task.CompletedTask;

    private void BeginSession(Guid pageId, string title, TimeEntry entry)
    {
        _sessionBase = TimeSpan.Zero;
        _sessionEntries = [entry.Id];
        ShowRunning(pageId, title, entry.StartedAt);
    }

    // The session is over (the last entry has ended): nothing runs; the note is asked for
    private async Task EndSessionAsync(TimeSpan total)
    {
        StopTicking();
        var title = RunningTitle;
        var entries = _sessionEntries;
        State = TimerState.Idle;
        RunningPageId = null;
        Elapsed = "";
        _sessionBase = TimeSpan.Zero;
        _sessionEntries = [];
        Changed?.Invoke();

        // A click on Stop by mistake isn't worth a question
        if (total >= TimeSpan.FromMinutes(1) && entries.Count > 0)
        {
            _noteEntries = entries;
            NoteSummary = $"{TimeService.Format(total)} on {(title.Length > 0 ? title : "this page")}";
            NoteText = "";
            IsNotePromptOpen = true;
            NoteFocus = 0;
        }

        await Task.CompletedTask;
    }

    // ---------- The note, asked for when the timer stops ----------

    private List<Guid> _noteEntries = [];

    /// <summary>The sidebar card asking "What did you work on?" after a stop.</summary>
    [ObservableProperty] public partial bool IsNotePromptOpen { get; private set; }

    /// <summary>"45m on Product launch".</summary>
    [ObservableProperty] public partial string NoteSummary { get; private set; } = "";

    [ObservableProperty] public partial string NoteText { get; set; } = "";

    /// <summary>Set to 0 to put the caret in the note box when the card opens (see FocusRequest).</summary>
    [ObservableProperty] public partial int? NoteFocus { get; set; }

    [RelayCommand]
    private async Task SaveNoteAsync()
    {
        var entries = _noteEntries;
        var text = NoteText;
        CloseNotePrompt();
        if (text.Trim().Length > 0)
            await Task.Run(() => time.SetNoteAsync(entries, text));
    }

    [RelayCommand]
    private void SkipNote() => CloseNotePrompt();

    private void CloseNotePrompt()
    {
        IsNotePromptOpen = false;
        NoteText = "";
        _noteEntries = [];
    }

    // ---------- Showing and ticking ----------

    private void ShowRunning(Guid pageId, string title, DateTimeOffset since)
    {
        RunningPageId = pageId;
        RunningTitle = title;
        State = TimerState.Running;
        _runningSince = since;
        _lastTickAt = clock.UtcNow;
        _awaySince = null;
        _ticks = 0;
        ShowElapsed();
        RememberSeen(_lastTickAt);

        StopTicking();
        _ticking = new CancellationTokenSource();
        TickEverySecond(_ticking.Token);
    }

    private void StopTicking()
    {
        _ticking?.Cancel();
        _ticking = null;
        _awaySince = null;
    }

    // async void: nothing awaits it; it ends when the timer stops. PeriodicTimer continues on the UI thread
    // (the await keeps the UI's synchronization context), so the properties can be set directly.
    private async void TickEverySecond(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
                await TickAsync();
        }
        catch (OperationCanceledException)
        {
            // stopped
        }
    }

    /// <summary>One second of a running timer: the clock face, and whether you've been away.</summary>
    internal async Task TickAsync()
    {
        if (!IsRunning)
            return;

        try
        {
            var now = clock.UtcNow;
            ShowElapsed();
            var sinceLastTick = now - _lastTickAt;
            _lastTickAt = now;

            if (++_ticks % 60 == 0)
                RememberSeen(now); // so a crash or a kill can be told apart from "closed a minute ago"
            if (_asking)
                return;

            if (sinceLastTick > SleepGap)
                await AskAboutAwayAsync(now - sinceLastTick, now, "The computer was asleep or locked.");
            else
                await CheckIdleAsync(now);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Trace.WriteLine(e); // a failed check mustn't stop the clock, or raise an error every second
        }
    }

    private void ShowElapsed() => Elapsed = TimeService.FormatClock(_sessionBase + RunningFor);

    // ---------- Time away ----------

    // Idle for the time set in the settings: remembered; asked about when you come back (that's when you can answer)
    private async Task CheckIdleAsync(DateTimeOffset now)
    {
        var minutes = settings.Current.IdleMinutes;
        if (minutes <= 0 || idle.GetIdleTime() is not { } idleFor)
        {
            _awaySince = null;
            return;
        }

        if (idleFor >= TimeSpan.FromMinutes(minutes))
        {
            _awaySince ??= now - idleFor;
        }
        else if (_awaySince is { } since)
        {
            _awaySince = null;
            await AskAboutAwayAsync(since, now, "You were away from the computer.");
        }
    }

    /// <summary>The timer kept counting while you were away: remove that time, keep it, or stop where you left.</summary>
    private async Task AskAboutAwayAsync(DateTimeOffset since, DateTimeOffset until, string reason)
    {
        _asking = true;
        try
        {
            var away = TimeService.Format(until - since);
            var left = since.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture);
            var page = RunningTitle.Length > 0 ? $"“{RunningTitle}”" : "this page";
            var choice = await dialogs.ChooseAsync("Were you away?",
                $"{reason} The timer on {page} kept counting for {away} (from {left}).",
                [$"Remove the {away} and keep going", "Keep the time", $"Stop the timer at {left}"]);

            if (choice == 0)
                await RemoveAwayAsync(since, until);
            else if (choice == 2)
                await StopAtAsync(since);
        }
        finally
        {
            _asking = false;
            _lastTickAt = clock.UtcNow;
        }
    }

    private async Task RemoveAwayAsync(DateTimeOffset since, DateTimeOffset until)
    {
        if (await Task.Run(() => time.RemoveAwayTimeAsync(since, until)) is not var (ended, running))
            return;

        _sessionBase += ended?.Duration(clock.UtcNow) ?? TimeSpan.Zero;
        _sessionEntries.Add(running.Id);
        _runningSince = running.StartedAt;
        ShowElapsed();
        Changed?.Invoke();
    }

    private async Task StopAtAsync(DateTimeOffset at)
    {
        var ended = await Task.Run(() => time.StopAsync(at));
        await EndSessionAsync(_sessionBase + (ended?.Duration(clock.UtcNow) ?? TimeSpan.Zero));
    }

    // While a timer runs, the settings file says when the app was last seen: a timer found running at the next
    // start is compared with it (ClosedFor). Saved in the background; losing a write only makes that time less exact.
    private void RememberSeen(DateTimeOffset when) =>
        _ = Task.Run(async () =>
        {
            try { await settings.SaveAsync(settings.Current with { LastSeenAt = when }); }
            catch (Exception e) { Trace.WriteLine(e); }
        });

    /// <summary>At startup: a timer left running (e.g. the app was closed) keeps running, after asking if it should.</summary>
    [RelayCommand]
    private async Task LoadAsync()
    {
        if (await Task.Run(() => time.GetRunningAsync()) is not { } running)
            return;

        var title = (await Task.Run(() => pages.GetByIdAsync(running.PageId)))?.Title ?? "";
        var seen = settings.Current.LastSeenAt; // before ShowRunning writes a new one
        _sessionBase = TimeSpan.Zero;
        _sessionEntries = [running.Id];
        ShowRunning(running.PageId, title, running.StartedAt);

        var now = clock.UtcNow;
        if (seen is { } closedAt && closedAt > running.StartedAt && now - closedAt >= ClosedFor)
        {
            await AskAboutAwayAsync(closedAt, now, "NetNote was closed while the timer was running.");
        }
        else if (now - running.StartedAt >= LongTimer)
        {
            // No idea when it was last used: stop it now, to correct the entry's length by hand, or leave it
            var ran = TimeService.Format(now - running.StartedAt);
            var choice = await dialogs.ChooseAsync("Timer still running",
                $"The timer on {(title.Length > 0 ? $"“{title}”" : "a page")} has been running for {ran}. " +
                "If you stopped working earlier, stop it and fix the length in the page's time list.",
                ["Keep it running", "Stop it now"]);
            if (choice == 1)
                await StopAsync();
        }
    }

    /// <summary>The running timer's page title, when it wasn't known at startup.</summary>
    internal void SetRunningTitle(Guid pageId, string title)
    {
        if (RunningPageId == pageId)
            RunningTitle = title;
    }

    // ---------- Weekly report ----------

    private DateTimeOffset _weekStart = StartOfWeek(DateTimeOffset.Now);

    public ObservableCollection<ReportItemViewModel> Report { get; } = [];

    [ObservableProperty] public partial string WeekLabel { get; private set; } = "";
    [ObservableProperty] public partial string WeekTotal { get; private set; } = "";
    [ObservableProperty] public partial bool HasReport { get; private set; }

    [RelayCommand]
    private Task LoadReportAsync() => ShowWeekAsync(_weekStart);

    [RelayCommand]
    private Task PreviousWeekAsync() => ShowWeekAsync(_weekStart.AddDays(-7));

    [RelayCommand]
    private Task NextWeekAsync() => ShowWeekAsync(_weekStart.AddDays(7));

    private async Task ShowWeekAsync(DateTimeOffset start)
    {
        _weekStart = start;
        var end = start.AddDays(7);
        var pages = await Task.Run(() => time.GetReportAsync(start, end));

        Report.Clear();
        foreach (var page in pages)
            Report.Add(new ReportItemViewModel(page.PageId, page.Title, page.Icon, TimeService.Format(page.Time), this));
        HasReport = Report.Count > 0;
        WeekTotal = TimeService.Format(pages.Aggregate(TimeSpan.Zero, (sum, p) => sum + p.Time));
        WeekLabel = $"{start.ToString("MMM d", CultureInfo.CurrentCulture)} – {end.AddDays(-1).ToString("MMM d", CultureInfo.CurrentCulture)}";
    }

    /// <summary>The week shown in the report, as CSV (one line per entry), for spreadsheets or invoices.</summary>
    [RelayCommand]
    private async Task ExportCsvAsync()
    {
        var name = $"NetNote time {_weekStart:yyyy-MM-dd}.csv";
        if (await dialogs.PickSaveFileAsync("Export time as CSV", name, "CSV", "*.csv") is not { } path)
            return;

        var start = _weekStart;
        await Task.Run(() => time.SaveCsvAsync(start, start.AddDays(7), path));
        await dialogs.OpenFolderAsync(Path.GetDirectoryName(path)!);
    }

    // Weeks start on Monday, in local time
    private static DateTimeOffset StartOfWeek(DateTimeOffset now)
    {
        var date = now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7));
        return new DateTimeOffset(date, now.Offset);
    }
}

/// <summary>One page in the weekly report.</summary>
public partial class ReportItemViewModel(Guid pageId, string title, string? icon, string time, TimeTrackerViewModel tracker)
    : ViewModelBase
{
    public string Title { get; } = title;
    public string? Icon { get; } = icon;
    public bool HasIcon => Icon is not null;
    public string Time { get; } = time;

    [RelayCommand]
    private Task OpenAsync() => tracker.OpenPageAsync(pageId);
}
