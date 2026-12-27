using NetNote.Core.Enums;
using NetNote.Core.Models;
using NetNote.Core.Services;

namespace NetNote.Tests;

public class CalloutToneTests
{
    [Theory]
    [InlineData("\U0001F4A1", null, "yellow")]   // no colour chosen: the one that goes with the icon
    [InlineData("⚠️", null, "orange")]
    [InlineData("✅", null, "green")]
    [InlineData("\U0001F680", null, "gray")]     // an icon with no preset
    [InlineData("\U0001F4A1", "purple", "purple")] // a chosen colour wins
    [InlineData("\U0001F4A1", "chartreuse", "yellow")] // not a colour we know
    public void ToneFor(string icon, string? chosen, string expected) => Assert.Equal(expected, CalloutPresets.ToneFor(icon, chosen));

    [Fact]
    public async Task SetCallout_SavesIconAndColourTogether_ColourAlone_AndClearsAnUnknownOne()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var callout = await db.Blocks.CreateAsync(page.Id, BlockType.Callout, "text");
        Assert.Null(callout.Props.Tone); // new callouts take their colour from the icon

        var warning = CalloutPresets.All.Single(p => p.Label == "Warning");
        var saved = await db.Blocks.SetCalloutAsync(callout.Id, warning.Icon, warning.Tone);
        Assert.Equal((warning.Icon, "orange"), (saved.Props.Icon, saved.Props.Tone));

        saved = await db.Blocks.SetCalloutAsync(callout.Id, icon: null, "blue"); // just the colour: the icon stays
        Assert.Equal((warning.Icon, "blue"), (saved.Props.Icon, saved.Props.Tone));

        saved = await db.Blocks.SetCalloutAsync(callout.Id, icon: null, "chartreuse");
        Assert.Null(saved.Props.Tone);

        // It's stored: read it back
        Assert.Equal(warning.Icon, (await db.Blocks.GetByPageAsync(page.Id)).Single().Props.Icon);
    }

    [Fact]
    public async Task OnlyCalloutsHaveAColour()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var paragraph = await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "text");

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Blocks.SetCalloutAsync(paragraph.Id, null, "blue"));

        // A type change drops the colour with the other callout props
        var callout = await db.Blocks.CreateAsync(page.Id, BlockType.Callout, "x");
        await db.Blocks.SetCalloutAsync(callout.Id, null, "red");
        var plain = await db.Blocks.ChangeTypeAsync(callout.Id, BlockType.Paragraph);
        Assert.Null(plain.Props.Tone);
    }

    [Fact]
    public void TheMenusKinds_AreDistinctInIconAndColour()
    {
        Assert.Equal(CalloutPresets.All.Count, CalloutPresets.All.Select(p => p.Icon).Distinct().Count());
        Assert.Equal(CalloutPresets.All.Count, CalloutPresets.All.Select(p => p.Tone).Distinct().Count());
    }
}
