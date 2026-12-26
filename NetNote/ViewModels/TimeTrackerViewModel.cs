using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Abstractions;
using NetNote.Core.Services;

namespace NetNote.ViewModels;

/// <summary>
/// The time tracker, shared by the whole window: the running timer (shown in the sidebar, ticking every
/// second), start/stop for a page, and the weekly report.
/// </summary>
public partial class TimeTrackerViewModel(TimeService time, IClock clock, NetNote.Dialogs.IDialogService dialogs) : ViewModelBase
{
    private DateTimeOffset _runningSince;
    private CancellationTokenSource? _ticking;

    /// <summary>Opens a page (the sidebar shows it); set by the main window.</summary>
    public Func<Guid, Task> OpenPageAsync { get; set; } = _ => Task.CompletedTask;

    /// <summary>Raised after the timer started or stopped (editors refresh their page's total).</summary>
    public event Action? Changed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    public partial Guid? RunningPageId { get; private set; }

    public bool IsRunning => RunningPageId is not null;

    [ObservableProperty] public partial string RunningTitle { get; private set; } = "";

    /// <summary>The running timer, "0:12:34"; ticks every second.</summary>
    [ObservableProperty] public partial string Elapsed { get; private set; } = "";

    public TimeSpan RunningFor => IsRunning ? clock.UtcNow - _runningSince : TimeSpan.Zero;

    /// <summary>At startup: a timer left running (e.g. the app was closed) keeps running.</summary>
    [RelayCommand]
    private async Task LoadAsync()
    {
        if (await Task.Run(() => time.GetRunningAsync()) is { } running)
            ShowRunning(running.PageId, "", running.StartedAt);
    }

    [RelayCommand]
    private async Task StartAsync(PageNodeViewModel page)
    {
        var entry = await Task.Run(() => time.StartAsync(page.Id));
        ShowRunning(page.Id, page.Title, entry.StartedAt);
        Changed?.Invoke();
    }

    [RelayCommand]
    private async Task StopAsync()
    {
        await Task.Run(() => time.StopAsync());
        _ticking?.Cancel();
        RunningPageId = null;
        Elapsed = "";
        Changed?.Invoke();
    }

    [RelayCommand]
    private Task OpenRunningPageAsync() => RunningPageId is { } id ? OpenPageAsync(id) : Task.CompletedTask;

    private void ShowRunning(Guid pageId, string title, DateTimeOffset since)
    {
        RunningPageId = pageId;
        RunningTitle = title;
        _runningSince = since;
        Tick();

        _ticking?.Cancel();
        _ticking = new CancellationTokenSource();
        TickEverySecond(_ticking.Token);
    }

    // async void: nothing awaits it; it ends when the timer stops. PeriodicTimer continues on the UI thread
    // (the await keeps the UI's synchronization context), so the property can be set directly.
    private async void TickEverySecond(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
                Tick();
        }
        catch (OperationCanceledException)
        {
            // stopped
        }
    }

    private void Tick() => Elapsed = TimeService.FormatClock(RunningFor);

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
