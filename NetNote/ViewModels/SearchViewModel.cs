using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Models;
using NetNote.Core.Services;

namespace NetNote.ViewModels;

/// <summary>
/// The Ctrl+K search box: searches as you type, arrows pick a result, Enter opens it, Esc closes.
/// Opening a result is done by whoever created this (the main window), through <c>openResult</c>.
/// With nothing typed, it lists the recently opened pages (from <c>recentPages</c>).
/// </summary>
public partial class SearchViewModel(
    SearchService search, Func<SearchResult, Task> openResult, Func<IEnumerable<SearchResult>> recentPages)
    : ViewModelBase, IBlockKeyHandler
{
    // Short pause after typing before searching, so fast typing doesn't run a query per keystroke
    private static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(100);

    private CancellationTokenSource? _pendingSearch;
    private int _highlightedIndex;

    [ObservableProperty] public partial bool IsOpen { get; private set; }

    [ObservableProperty] public partial string Query { get; set; } = "";

    /// <summary>Set to focus the search box (see FocusRequest).</summary>
    [ObservableProperty] public partial int? FocusCaret { get; set; }

    public ObservableCollection<SearchResultViewModel> Results { get; } = [];

    /// <summary>True when something was typed and nothing matched.</summary>
    [ObservableProperty] public partial bool HasNoResults { get; private set; }

    /// <summary>True while the list shows recent pages instead of search results; the view adds a heading.</summary>
    [ObservableProperty] public partial bool ShowsRecent { get; private set; }

    [RelayCommand]
    private void Open()
    {
        Query = "";
        ShowRecent(); // Query may already have been "", so OnQueryChanged doesn't always run
        IsOpen = true;
        FocusCaret = 0;
    }

    [RelayCommand]
    private void Close()
    {
        _pendingSearch?.Cancel();
        IsOpen = false;
    }

    partial void OnQueryChanged(string value)
    {
        _pendingSearch?.Cancel();

        if (string.IsNullOrWhiteSpace(value))
        {
            ShowRecent();
            return;
        }

        _pendingSearch = new CancellationTokenSource();
        SearchLater(value, _pendingSearch.Token);
    }

    // async void: nothing awaits it; errors reach the app's error handler
    private async void SearchLater(string text, CancellationToken ct)
    {
        try
        {
            await Task.Delay(SearchDelay, ct);
        }
        catch (OperationCanceledException)
        {
            return; // typed again
        }

        IReadOnlyList<SearchResult> results;
        try
        {
            results = await Task.Run(() => search.SearchAsync(text, ct: ct));
        }
        catch (OperationCanceledException)
        {
            return; // typed again while this query ran: the newer search replaces it
        }

        if (ct.IsCancellationRequested)
            return; // a newer search is on its way: don't show stale results

        ShowResults(results, isRecent: false);
        HasNoResults = Results.Count == 0;
    }

    private void ShowRecent()
    {
        ShowResults(recentPages(), isRecent: true);
        HasNoResults = false;
    }

    private void ShowResults(IEnumerable<SearchResult> results, bool isRecent)
    {
        Results.Clear();
        foreach (var result in results)
            Results.Add(new SearchResultViewModel(result, this));

        ShowsRecent = isRecent && Results.Count > 0;
        Highlight(0);
    }

    private void Highlight(int index)
    {
        if (Results.Count == 0)
            return;

        _highlightedIndex = Math.Clamp(index, 0, Results.Count - 1);
        for (var i = 0; i < Results.Count; i++)
            Results[i].IsHighlighted = i == _highlightedIndex;
    }

    internal async Task ChooseAsync(SearchResultViewModel result)
    {
        Close();
        await openResult(result.Result);
    }

    // ---------- Keys in the search box ----------

    public bool OnKey(BlockKey key, BlockCaret caret)
    {
        switch (key)
        {
            case BlockKey.Up:
                Highlight(_highlightedIndex - 1);
                return true;
            case BlockKey.Down:
                Highlight(_highlightedIndex + 1);
                return true;
            case BlockKey.Enter:
                if (Results.Count > 0)
                    Results[_highlightedIndex].ChooseCommand.Execute(null);
                return true;
            case BlockKey.Escape:
                Close();
                return true;
            default:
                return false;
        }
    }

    public void OnFocusLost()
    {
        // Stays open: clicking a result moves the focus too. Esc or a click outside closes it.
    }
}

public partial class SearchResultViewModel(SearchResult result, SearchViewModel owner) : ViewModelBase
{
    public SearchResult Result { get; } = result;
    public string PageTitle => Result.PageTitle;

    /// <summary>The matching text; empty for a title match (the title is already shown).</summary>
    public string Snippet => Result.BlockId is null ? "" : Result.Snippet;

    [ObservableProperty] public partial bool IsHighlighted { get; set; }

    [RelayCommand]
    private Task ChooseAsync() => owner.ChooseAsync(this);
}
