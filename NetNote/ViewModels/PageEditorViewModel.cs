using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Enums;
using NetNote.Core.Services;
using NetNote.Dialogs;

namespace NetNote.ViewModels;

/// <summary>
/// The content area for one page: its title and its blocks.
/// A new instance is created each time a different page is selected.
/// Handles the keys that change the list of blocks: Enter, Backspace at the start, arrows between blocks.
/// </summary>
public partial class PageEditorViewModel : ViewModelBase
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

    public ObservableCollection<BlockViewModel> Blocks { get; } = [];

    /// <summary>True when the page has no blocks yet; the view shows a hint.</summary>
    public bool IsEmpty => Blocks.Count == 0;

    /// <summary>The editable page title. Typing updates the sidebar right away and saves shortly after.</summary>
    [ObservableProperty] public partial string Title { get; set; }

    /// <summary>Set to focus the title (see FocusRequest).</summary>
    [ObservableProperty] public partial int? TitleFocusCaret { get; set; }

    /// <summary>Keys in the title box: Enter / Down go to the first block.</summary>
    public IBlockKeyHandler TitleKeys { get; }

    public PageEditorViewModel(BlockService blocks, PageService pages, IDialogService dialogs, PageNodeViewModel page)
    {
        _blocks = blocks;
        _pages = pages;
        Dialogs = dialogs;
        Page = page;
        Title = page.Title;
        TitleKeys = new TitleKeyHandler(this);

        Blocks.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsEmpty));
            RenumberLists(); // inserting or removing a block can change list numbers below it
        };

        // A rename from the sidebar shows up in the title
        Page.PropertyChanged += OnPagePropertyChanged;
        _initialized = true;
    }

    /// <summary>
    /// Stops listening to the page node. The node lives on in the sidebar; without this,
    /// every editor ever opened would stay in memory through its event subscription.
    /// </summary>
    public void Close() => Page.PropertyChanged -= OnPagePropertyChanged;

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
    /// Numbers each run of consecutive numbered-list blocks 1, 2, 3...
    /// Numbers aren't stored: they follow from the order, so moving or deleting items can't leave gaps.
    /// </summary>
    internal void RenumberLists()
    {
        var number = 0;
        foreach (var block in Blocks)
        {
            number = block.IsNumbered ? number + 1 : 0;
            if (block.IsNumbered)
                block.ListNumber = number;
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

        Blocks.Clear();

        // Nested blocks aren't shown yet: only the top level of the page
        foreach (var block in pageBlocks.Where(b => b.ParentBlockId is null))
            Blocks.Add(new BlockViewModel(_blocks, this, block));
    }

    [RelayCommand]
    private async Task AddBlockAsync()
    {
        var block = await Task.Run(() => _blocks.CreateAsync(Page.Id, BlockType.Paragraph));

        var viewModel = new BlockViewModel(_blocks, this, block);
        Blocks.Add(viewModel);
        viewModel.RequestFocus(); // start typing right away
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

                if (index == 0)
                    return false;

                var previous = Blocks[index - 1];

                // Right after a divider: remove the divider (images are only removed with their x button)
                if (previous.IsDivider)
                {
                    DeleteBlockCommand.Execute(previous);
                    return true;
                }

                if (!previous.HasText)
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

            case BlockKey.MoveUp or BlockKey.MoveDown:
                if (!_busy)
                    MoveBlockCommand.Execute(new BlockMove(block, key == BlockKey.MoveUp ? -1 : +1, caret.Index));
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
            if (!Blocks[i].HasText)
                continue;

            Blocks[i].RequestFocus(caret);
            return true;
        }

        return false;
    }

    // ---------- Structural edits ----------

    public sealed record BlockSplit(BlockViewModel Block, int CaretIndex);
    public sealed record BlockMove(BlockViewModel Block, int Direction, int CaretIndex);

    /// <summary>Alt+Up / Alt+Down: swap the block with its neighbour.</summary>
    [RelayCommand]
    private async Task MoveBlockAsync(BlockMove move)
    {
        var block = move.Block;
        var index = Blocks.IndexOf(block);
        var target = index + move.Direction;
        if (target < 0 || target >= Blocks.Count)
            return;

        // Where it goes, expressed as "after which block" (null = to the top)
        Guid? afterId = move.Direction < 0
            ? target > 0 ? Blocks[target - 1].Id : null
            : Blocks[target].Id;

        _busy = true;
        try
        {
            await Task.Run(() => _blocks.MoveAfterAsync(block.Id, afterId));
            Blocks.Move(index, target);
            block.RequestFocus(move.CaretIndex); // its control may have been recreated: focus it again
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Enter: the text after the caret moves into a new block below.</summary>
    [RelayCommand]
    private async Task SplitBlockAsync(BlockSplit split)
    {
        var block = split.Block;

        _busy = true;
        try
        {
            // Enter on an empty list item ends the list: it becomes plain text instead of adding another item
            if (block.IsListItem && block.Content.Length == 0)
            {
                await ConvertToParagraphCoreAsync(block);
                return;
            }

            var caret = Math.Clamp(split.CaretIndex, 0, block.Content.Length);
            var textAfter = block.Content[caret..];

            // Lists continue; after a heading, quote or anything else you write normal text
            var newType = block.IsListItem ? block.Type : BlockType.Paragraph;

            var created = await Task.Run(() => _blocks.InsertAfterAsync(block.Id, newType, textAfter));

            block.Content = block.Content[..caret]; // saved by the block's autosave

            var newBlock = new BlockViewModel(_blocks, this, created);
            Blocks.Insert(Blocks.IndexOf(block) + 1, newBlock);
            newBlock.RequestFocus(0);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Backspace at the start of a paragraph: append its text to the block above and delete it.</summary>
    [RelayCommand]
    private async Task MergeIntoPreviousAsync(BlockViewModel block)
    {
        var previous = Blocks[Blocks.IndexOf(block) - 1];

        _busy = true;
        try
        {
            // Its text moves to the previous block, so a pending save of this block is no longer needed
            await block.CancelSavesAsync();
            await Task.Run(() => _blocks.DeleteAsync(block.Id));

            var caret = previous.Content.Length; // where the two texts meet
            previous.Content += block.Content;   // saved by the previous block's autosave
            Blocks.Remove(block);
            previous.RequestFocus(caret);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Adds an empty paragraph right below a block, by default with the cursor in it.</summary>
    internal async Task InsertParagraphAfterAsync(BlockViewModel block, bool focus = true)
    {
        var created = await Task.Run(() => _blocks.InsertAfterAsync(block.Id, BlockType.Paragraph));

        var newBlock = new BlockViewModel(_blocks, this, created);
        Blocks.Insert(Blocks.IndexOf(block) + 1, newBlock);
        if (focus)
            newBlock.RequestFocus(0);
    }

    /// <summary>Deletes a block (soft delete) and removes it from the page.</summary>
    [RelayCommand]
    internal async Task DeleteBlockAsync(BlockViewModel block)
    {
        await block.CancelSavesAsync(); // a late autosave would hit a deleted block
        await Task.Run(() => _blocks.DeleteAsync(block.Id));
        Blocks.Remove(block);
    }

    [RelayCommand]
    private async Task ConvertToParagraphAsync(BlockViewModel block)
    {
        _busy = true;
        try
        {
            await ConvertToParagraphCoreAsync(block);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task ConvertToParagraphCoreAsync(BlockViewModel block)
    {
        var updated = await Task.Run(() => _blocks.ChangeTypeAsync(block.Id, BlockType.Paragraph));
        block.Apply(updated);
    }
}
