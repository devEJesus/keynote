using NetNote.Core.Enums;

namespace NetNote.Tests;

public class TemplateTests
{
    [Fact]
    public async Task SaveAsTemplate_ThenCreateFromIt_CopiesBlocksWithNesting()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Meeting", null))!;
        await db.Pages.SetIconAsync(page.Id, "📅");
        var parent = await db.Blocks.CreateAsync(page.Id, BlockType.Todo, "Agenda");
        await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "Item", parent.Id);

        var template = await db.Templates.SaveAsTemplateAsync(page.Id);
        Assert.Equal(["Meeting"], (await db.Templates.GetTemplatesAsync()).Select(t => t.Title));

        var created = await db.Templates.CreateFromTemplateAsync(template.Id, parentId: null);
        Assert.Equal("Meeting", created.Title);
        Assert.Equal("📅", created.Icon);

        var copied = await db.Blocks.GetByPageAsync(created.Id);
        Assert.Equal(["Agenda", "Item"], copied.Select(b => b.Content));
        Assert.Equal(copied[0].Id, copied[1].ParentBlockId);
        Assert.DoesNotContain(copied, b => b.Id == parent.Id);
    }

    [Fact]
    public async Task Duplicate_GoesUnderTheSameParent()
    {
        await using var db = await TestDatabase.CreateAsync();
        var parent = (await db.Pages.CreateAsync("Parent", null))!;
        var page = (await db.Pages.CreateAsync("Notes", parent.Id))!;
        await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "text");

        var copy = await db.Templates.DuplicateAsync(page.Id);

        Assert.Equal("Notes (copy)", copy.Title);
        Assert.Equal(parent.Id, copy.ParentId);
        Assert.Equal(["text"], (await db.Blocks.GetByPageAsync(copy.Id)).Select(b => b.Content));
    }
}
