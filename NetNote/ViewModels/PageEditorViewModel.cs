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
public partial class PageEditorViewModel : ViewModelBase, IBlockDropHandler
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
    // Each edit records how to undo and redo it. Undo/redo replay these same methods; the history
    // ignores what they record meanwhile (see UndoHistory.IsReplaying).

    public sealed record BlockSplit(BlockViewModel Block, int CaretIndex);
    public sealed record BlockMove(BlockViewModel Block, int Direction, int CaretIndex);
    public sealed record BlockDrop(BlockViewModel Block, int InsertIndex);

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

    /// <summary>Alt+Up / Alt+Down: swap the block with its neighbour.</summary>
    [RelayCommand]
    private async Task MoveBlockAsync(BlockMove move)
    {
        var index = Blocks.IndexOf(move.Block);
        var target = index + move.Direction;
        if (target < 0 || target >= Blocks.Count)
            return;

        await RunBusyAsync(() => MoveToPositionAsync(move.Block, target));
        move.Block.RequestFocus(move.CaretIndex); // its control may have been recreated: focus it again
    }

    // Dragging a block by its handle (see BlockDragDrop)
    bool IBlockDropHandler.CanDrop(BlockViewModel dragged, int insertIndex)
    {
        var index = Blocks.IndexOf(dragged);

        // The gaps right before and right after the block itself would leave it where it is
        return !_busy && index >= 0 && insertIndex != index && insertIndex != index + 1;
    }

    void IBlockDropHandler.Drop(BlockViewModel dragged, int insertIndex) =>
        DropBlockCommand.Execute(new BlockDrop(dragged, insertIndex));

    [RelayCommand]
    private Task DropBlockAsync(BlockDrop drop)
    {
        // A gap index counts the block itself; its final position doesn't
        var index = Blocks.IndexOf(drop.Block);
        var position = drop.InsertIndex > index ? drop.InsertIndex - 1 : drop.InsertIndex;
        return RunBusyAsync(() => MoveToPositionAsync(drop.Block, position));
    }

    /// <summary>Moves a block so that it ends up at <paramref name="position"/> in the list.</summary>
    private async Task MoveToPositionAsync(BlockViewModel block, int position)
    {
        EndTyping();
        var from = Blocks.IndexOf(block);
        if (from == position)
            return;

        // The service wants "after which block" (null = to the top), counted without the moving block
        var others = Blocks.Where(b => b != block).ToList();
        Guid? afterId = position > 0 ? others[position - 1].Id : null;

        await Task.Run(() => _blocks.MoveAfterAsync(block.Id, afterId));
        Blocks.Move(from, position);

        Record(() => MoveToPositionAsync(block, from), () => MoveToPositionAsync(block, position));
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

        var created = await Task.Run(() => _blocks.InsertAfterAsync(block.Id, newType, before[caret..]));

        block.SetContent(before[..caret]); // saved by the block's autosave

        var newBlock = new BlockViewModel(_blocks, this, created);
        var newState = newBlock.CaptureState();
        Blocks.Insert(Blocks.IndexOf(block) + 1, newBlock);
        newBlock.RequestFocus(0);

        Record(
            undo: async () =>
            {
                await RemoveAsync(newBlock);
                block.SetContent(before);
                block.RequestFocus(caret);
            },
            redo: async () =>
            {
                await RecreateAsync(newBlock, Blocks.IndexOf(block) + 1, newState);
                block.SetContent(before[..caret]);
                newBlock.RequestFocus(0);
            });
    });

    /// <summary>Backspace at the start of a paragraph: append its text to the block above and delete it.</summary>
    [RelayCommand]
    private Task MergeIntoPreviousAsync(BlockViewModel block) => RunBusyAsync(async () =>
    {
        EndTyping();
        var previous = Blocks[Blocks.IndexOf(block) - 1];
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
                await RecreateAsync(block, Blocks.IndexOf(previous) + 1, state);
                block.RequestFocus(0);
            },
            redo: async () =>
            {
                await RemoveAsync(block);
                previous.SetContent(previousBefore + state.Content);
                previous.RequestFocus(previousBefore.Length);
            });
    });

    /// <summary>Adds an empty paragraph right below a block, by default with the cursor in it.</summary>
    internal async Task InsertParagraphAfterAsync(BlockViewModel block, bool focus = true)
    {
        var created = await Task.Run(() => _blocks.InsertAfterAsync(block.Id, BlockType.Paragraph));
        Insert(new BlockViewModel(_blocks, this, created), Blocks.IndexOf(block) + 1, focus);
    }

    // Shows a block that was just created, and records it (undo removes it again)
    private void Insert(BlockViewModel newBlock, int index, bool focus)
    {
        EndTyping();
        var state = newBlock.CaptureState();
        Blocks.Insert(index, newBlock);
        if (focus)
            newBlock.RequestFocus(0);

        Record(() => RemoveAsync(newBlock), () => RecreateAsync(newBlock, index, state));
    }

    /// <summary>Deletes a block (soft delete) and removes it from the page.</summary>
    [RelayCommand]
    internal async Task DeleteBlockAsync(BlockViewModel block)
    {
        EndTyping();
        var index = Blocks.IndexOf(block);
        var state = block.CaptureState();

        await RemoveAsync(block);

        Record(() => RecreateAsync(block, index, state), () => RemoveAsync(block));
    }

    // Deletes a block without recording anything (the callers record their own step)
    private async Task RemoveAsync(BlockViewModel block)
    {
        await block.CancelSavesAsync(); // a late autosave would hit a deleted block
        await Task.Run(() => _blocks.DeleteAsync(block.Id));
        Blocks.Remove(block);
    }

    /// <summary>
    /// Undo of a delete: there is no "undelete" for blocks, so a new row is created at the same place
    /// and given the old block's type, props and text. The same ViewModel takes over the new row, so
    /// older undo steps that refer to it keep working.
    /// </summary>
    private async Task RecreateAsync(BlockViewModel block, int index, BlockViewModel.State state)
    {
        var created = await Task.Run(async () =>
        {
            if (index > 0)
                return await _blocks.InsertAfterAsync(Blocks[index - 1].Id, BlockType.Paragraph);

            var first = await _blocks.CreateAsync(Page.Id, BlockType.Paragraph);
            return await _blocks.MoveAfterAsync(first.Id, null); // to the top
        });

        block.Rebind(created);
        Blocks.Insert(index, block);
        await block.RestoreStateAsync(state);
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
        return _history.UndoAsync();
    });

    [RelayCommand]
    private Task RedoAsync() => RunBusyAsync(() =>
    {
        EndTyping();
        return _history.RedoAsync();
    });
}
