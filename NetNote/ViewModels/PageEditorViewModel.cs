using System.Collections.ObjectModel;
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
    private readonly BlockService _blocks;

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

    public PageEditorViewModel(BlockService blocks, IDialogService dialogs, PageNodeViewModel page)
    {
        _blocks = blocks;
        Dialogs = dialogs;
        Page = page;
        Blocks.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsEmpty));
            RenumberLists(); // inserting or removing a block can change list numbers below it
        };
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
                return FocusNeighbor(index, step: -1, caret: int.MaxValue);

            case BlockKey.Down when caret.OnLastLine:
                return FocusNeighbor(index, step: +1, caret: 0);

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
