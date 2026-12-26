using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;

namespace NetNote.UiTests;

/// <summary>Parts must appear when a block changes type while on screen, not only when the page loads.</summary>
public class PartAppearsTests
{
    [AvaloniaFact]
    public async Task TypingBrackets_ShowsTheCheckboxRightAway()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        var block = await app.FirstBlockAsync();

        await app.TypeAsync("[] ");
        await app.WaitUntilAsync(() => block.IsTodo);
        await app.SettleAsync();

        Assert.Contains(app.Window.GetVisualDescendants().OfType<CheckBox>(), c => c.DataContext == block && c.IsEffectivelyVisible);
    }

    [AvaloniaTheory]
    [InlineData(NetNote.Core.Enums.BlockType.Toggle, "marker")]
    [InlineData(NetNote.Core.Enums.BlockType.Callout, "marker")]
    [InlineData(NetNote.Core.Enums.BlockType.Code, "language")]
    public async Task ChangingTheType_ShowsItsPartRightAway(NetNote.Core.Enums.BlockType type, string buttonClass)
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        var block = await app.FirstBlockAsync();

        await block.ApplySlashCommandCommand.ExecuteAsync(NetNote.ViewModels.SlashCommand.All.First(c => c.Type == type));
        await app.SettleAsync();

        Assert.Contains(app.Window.GetVisualDescendants().OfType<Button>(),
            b => b.Classes.Contains(buttonClass) && b.DataContext == block && b.IsEffectivelyVisible);
    }
}
