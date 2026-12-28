using System.Runtime.CompilerServices;
using Avalonia.Headless.XUnit;
using NetNote.Core.Enums;
using NetNote.ViewModels;

namespace NetNote.UiTests;

/// <summary>A page that has been left must be freeable: an app that stays open all day mustn't grow with every page opened.</summary>
public class MemoryTests
{
    // In its own method so that nothing here (not even a hoisted local of the async test) keeps the page alive
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Editor, WeakReference Block, Guid PageId) Watch(PageEditorViewModel editor) =>
        (new WeakReference(editor), new WeakReference(editor.Blocks[3]), editor.Page.Id);

    [AvaloniaFact]
    public async Task APageThatWasLeft_CanBeCollected_WithItsBlocks()
    {
        await using var app = await AppUnderTest.StartAsync();
        var first = await app.NewPageAsync();
        for (var i = 0; i < 30; i++)
            await app.Db.Blocks.CreateAsync(first.Page.Id, BlockType.Paragraph, $"line {i}");
        await first.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();
        first = null!;

        var (editor, block, pageId) = Watch(app.Main.Editor!);

        await app.NewPageAsync(); // leaves the first page for another one
        await app.SettleAsync();
        Assert.NotEqual(pageId, app.Main.Editor!.Page.Id);

        for (var i = 0; i < 5 && (editor.IsAlive || block.IsAlive); i++)
        {
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            await Task.Delay(30);
        }

        Assert.False(block.IsAlive, "a block of the page that was left is still in memory");
        Assert.False(editor.IsAlive, "the editor of the page that was left is still in memory");
    }
}
