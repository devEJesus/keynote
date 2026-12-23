using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NetNote.Core.Enums;
using NetNote.Core.Import;
using NetNote.Core.Models;

namespace NetNote.UiTests;

/// <summary>
/// On a long, scrolled page, a block growing (a line wrapping while typing) made the virtualized list rebuild
/// its rows, which took the TextBox being typed in off the screen: the focus was gone mid-sentence.
/// </summary>
public class LongPageTypingTests
{
    [AvaloniaFact]
    public async Task TypingALongParagraph_FarDownALongPage_KeepsFocusAndEveryCharacter()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        var lines = Enumerable.Range(0, 300).Select(i => new ParsedBlock(BlockType.Paragraph, $"Block {i}", BlockProps.Empty, 0));
        await app.Db.Blocks.InsertParsedAsync(editor.Page.Id, null, lines.ToList());
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();

        var block = editor.Blocks[150];
        await app.FocusAsync(block); // scrolls far down the page
        await app.SettleAsync();

        for (var i = 0; i < 100; i++)
        {
            foreach (var c in " grows")
                app.Window.KeyTextInput(c.ToString());
            Dispatcher.UIThread.RunJobs();
            Assert.Same(block, (app.Window.FocusManager?.GetFocusedElement() as Avalonia.Controls.Control)?.DataContext);
        }

        Assert.Equal("Block 150" + string.Concat(Enumerable.Repeat(" grows", 100)), block.Content);
    }
}
