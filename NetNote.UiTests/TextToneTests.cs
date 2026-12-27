using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using NetNote.Core.Enums;
using NetNote.Core.Formatting;
using NetNote.Core.Models;
using NetNote.Settings;
using NetNote.ViewModels;

namespace NetNote.UiTests;

/// <summary>Coloured and highlighted text, and coloured callouts, in the real window.</summary>
public class TextToneTests
{
    [AvaloniaFact]
    public async Task TheToolbarColour_WrapsTheSelection_Undoes_AndShowsColoured()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        var block = await app.FirstBlockAsync();
        await app.TypeAsync("make this red");
        await app.SettleAsync();
        var box = app.Window.GetVisualDescendants().OfType<TextBox>().First(t => t.Classes.Contains("block") && t.IsFocused);
        box.SelectionStart = 5;
        box.SelectionEnd = 9; // "this"
        await app.SettleAsync();
        Assert.True(block.IsSelectionToolbarOpen);

        block.StartColorsCommand.Execute(null);
        Assert.True(block.ShowsColors);
        block.ApplyInkCommand.Execute("red");

        Assert.Equal("make <span class=\"nn-red\">this</span> red", block.Content);
        Assert.True(block.ShowsToolbarButtons); // back to the buttons, the words still selected
        block.StartColorsCommand.Execute(null);
        block.ApplyMarkCommand.Execute("yellow");
        Assert.Equal("make <span class=\"nn-red\"><mark class=\"nn-yellow\">this</mark></span> red", block.Content); // properly nested either way

        await app.Editor.UndoCommand.ExecuteAsync(null);
        await app.Editor.UndoCommand.ExecuteAsync(null);
        Assert.Equal("make this red", block.Content);
    }

    [AvaloniaFact]
    public async Task ColouredText_IsShownInItsTone_AndFollowsLightAndDark()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Paragraph,
            "plain <span class=\"nn-red\">red</span> and <mark class=\"nn-green\">marked</mark>");
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();

        var shown = app.Window.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.Classes.Contains("rendered") && t.IsEffectivelyVisible && t.Inlines is { Count: > 0 });
        var runs = shown.Inlines!.OfType<Run>().ToList();
        Assert.Equal(["plain ", "red", " and ", "marked"], runs.Select(r => r.Text));

        IBrush? Ink(Run r) => r.Foreground;
        Color? InkColor(Run r) => (Ink(r) as ISolidColorBrush)?.Color;
        var redInk = InkColor(runs[1]);
        Assert.NotNull(redInk);
        Assert.NotEqual(redInk, InkColor(runs[0])); // normal text keeps the normal colour
        Assert.NotNull(runs[3].Background);

        // The calm/vivid switch recolours the runs that are already on screen
        var service = new ThemeService();
        try
        {
            service.Apply(new AppSettings { Theme = AppTheme.Light, Content = ContentStyle.Vivid });
            await app.SettleAsync();
            Assert.NotEqual(redInk, InkColor(runs[1]));
        }
        finally
        {
            service.Apply(new AppSettings());
        }
    }

    [AvaloniaFact]
    public async Task ClickingColouredText_PutsTheCaretInTheRightPlace()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        var raw = "a <span class=\"nn-blue\">bee</span> c";
        var block = await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Paragraph, raw);
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();

        var vm = editor.Blocks[0];
        vm.BeginEditAtShown(3); // between the first and second "e" of "bee": shown "a bee c" → after "a be"
        await app.SettleAsync();

        var caret = app.Window.GetVisualDescendants().OfType<TextBox>().First(t => t.Classes.Contains("block") && t.IsFocused).CaretIndex;
        Assert.Equal(raw.IndexOf("ee</span>", StringComparison.Ordinal), caret); // after the "b", not on a letter of the tag
        Assert.Equal(block.Id, vm.Id);
    }

    [AvaloniaFact]
    public async Task ACalloutsIcon_OpensItsKinds_ChoosingOneSetsIconAndColour_UndoPutsItBack()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Callout, "Heads up");
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();
        var callout = editor.Blocks[0];

        Assert.Equal("yellow", callout.CalloutToneShown); // the default icon is a tip

        var danger = CalloutPresets.All.Single(p => p.Label == "Danger");
        await callout.ApplyCalloutKindCommand.ExecuteAsync(danger);
        Assert.Equal((danger.Icon, "red", "red"), (callout.CalloutIcon, callout.CalloutTone, callout.CalloutToneShown));

        await callout.SetCalloutToneCommand.ExecuteAsync("blue");
        Assert.Equal((danger.Icon, "blue"), (callout.CalloutIcon, callout.CalloutToneShown));

        // On screen: the box takes the tone
        await app.SettleAsync();
        var body = app.Window.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("callout") && b.IsEffectivelyVisible);
        Assert.Contains("tone-blue", body.Classes);
        Assert.Contains("tint", body.Classes);

        await editor.UndoCommand.ExecuteAsync(null);
        await editor.UndoCommand.ExecuteAsync(null);
        Assert.Equal(CalloutPresets.All.Single(p => p.Label == "Tip").Icon, callout.CalloutIcon);
        Assert.Equal("yellow", callout.CalloutToneShown);
    }

    [AvaloniaFact]
    public async Task OtherBlocks_HaveNoCalloutColour()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Paragraph, "text");
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();

        Assert.Null(editor.Blocks[0].CalloutToneShown);
        Assert.DoesNotContain(app.Window.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("tint") && b.IsEffectivelyVisible);
    }
}
