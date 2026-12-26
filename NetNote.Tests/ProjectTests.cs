using NetNote.Core.Enums;
using NetNote.Core.Formatting;
using NetNote.Core.Import;
using NetNote.Core.Models;
using NetNote.Core.Services;

namespace NetNote.Tests;

public class ProjectTests
{
    [Fact]
    public async Task Mark_MakesAnActiveProject_Unmark_RemovesIt_MarkAgain_KeepsItsSettings()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Website", null))!;
        Assert.Null(await db.Projects.GetAsync(page.Id));

        var project = await db.Projects.MarkAsync(page.Id);
        Assert.Equal(ProjectStatus.Active, project.Status);

        project = await db.Projects.SetStatusAsync(project, ProjectStatus.OnHold);
        project = await db.Projects.SetDeadlineAsync(project, new DateOnly(2027, 3, 1));
        project = await db.Projects.SetBudgetAsync(project, TimeSpan.FromHours(40));

        var saved = (await db.Projects.GetAsync(page.Id))!;
        Assert.Equal((ProjectStatus.OnHold, new DateOnly(2027, 3, 1), TimeSpan.FromHours(40)), (saved.Status, saved.Deadline, saved.Budget));

        await db.Projects.UnmarkAsync(saved);
        Assert.Null(await db.Projects.GetAsync(page.Id));
        Assert.Empty(await db.Projects.GetSummariesAsync(new DateOnly(2026, 12, 23)));

        var back = await db.Projects.MarkAsync(page.Id);
        Assert.Equal((ProjectStatus.OnHold, TimeSpan.FromHours(40)), (back.Status, back.Budget));
    }

    [Fact]
    public async Task Summary_CountsTheToDosAndTimeOfThePageAndItsSubpages()
    {
        await using var db = await TestDatabase.CreateAsync();
        var today = new DateOnly(2026, 12, 23);
        var page = (await db.Pages.CreateAsync("Website", null))!;
        var sub = (await db.Pages.CreateAsync("Design", page.Id))!;
        var other = (await db.Pages.CreateAsync("Elsewhere", null))!;

        await db.Blocks.InsertParsedAsync(page.Id, null, MarkdownReader.Read("- [ ] Write copy\n- [x] Buy domain"));
        await db.Blocks.InsertParsedAsync(sub.Id, null, MarkdownReader.Read("- [ ] Logo\n- [ ] Colours"));
        await db.Blocks.InsertParsedAsync(other.Id, null, MarkdownReader.Read("- [ ] Not this one"));

        var subTodos = (await db.Blocks.GetByPageAsync(sub.Id)).Where(b => b.Type == BlockType.Todo).ToList();
        await db.Blocks.SetDueAsync(subTodos[0].Id, today.AddDays(-2)); // overdue
        await db.Blocks.SetDueAsync(subTodos[1].Id, today.AddDays(3));

        var start = new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
        await db.Time.AddEntryAsync(sub.Id, start, start.AddHours(2));

        var project = await db.Projects.MarkAsync(page.Id);
        var summary = await db.Projects.SummarizeAsync(project, page.Title, null, today);

        Assert.Equal((1, 4, 3, 1), (summary.TasksDone, summary.TasksTotal, summary.TasksOpen, summary.TasksOverdue));
        Assert.Equal(TimeSpan.FromHours(2), summary.TimeTotal);
        Assert.Equal("Logo", InlineMarkdown.ToPlainText(summary.NextTask!.Block.Content));
    }

    [Fact]
    public void Summarize_ThisWeek_StartsOnMonday_AndCountsOnlyThePartAfter()
    {
        var today = new DateOnly(2026, 12, 23); // Wednesday; the week starts Monday the 21st
        var now = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 23)));
        var monday = new DateTimeOffset(2026, 12, 21, 0, 0, 0, now.Offset);
        var project = new Project(Guid.NewGuid(), ProjectStatus.Active, null, null, "d", now, now, null);
        TimeEntry Entry(DateTimeOffset s, DateTimeOffset? e) => new(Guid.NewGuid(), project.PageId, s, e, "d", s, s, null);

        var entries = new[]
        {
            Entry(monday.AddDays(-3), monday.AddDays(-3).AddHours(1)), // last week: 1h
            Entry(monday.AddHours(-1), monday.AddHours(2)),           // across Monday midnight: 2h of 3h this week
            Entry(now.AddMinutes(-30), null)                          // running: 30m
        };

        var summary = ProjectService.Summarize(project, "P", null, [], entries, today, now);

        Assert.Equal(TimeSpan.FromMinutes(60 + 180 + 30), summary.TimeTotal);
        Assert.Equal(TimeSpan.FromMinutes(120 + 30), summary.TimeThisWeek);
        Assert.Equal(0, summary.Progress);
    }

    [Fact]
    public async Task Summaries_ActiveFirst_ThenByDeadline_AndNotDeletedPages()
    {
        await using var db = await TestDatabase.CreateAsync();
        async Task<Guid> Add(string title, ProjectStatus status, DateOnly? deadline)
        {
            var page = (await db.Pages.CreateAsync(title, null))!;
            var project = await db.Projects.MarkAsync(page.Id);
            project = await db.Projects.SetStatusAsync(project, status);
            await db.Projects.SetDeadlineAsync(project, deadline);
            return page.Id;
        }

        await Add("Done thing", ProjectStatus.Done, null);
        await Add("Later", ProjectStatus.Active, new DateOnly(2027, 6, 1));
        await Add("Idea", ProjectStatus.Planned, null);
        await Add("Soon", ProjectStatus.Active, new DateOnly(2027, 1, 10));
        var gone = await Add("Gone", ProjectStatus.Active, null);
        await db.Pages.DeleteAsync(gone);

        var titles = (await db.Projects.GetSummariesAsync(new DateOnly(2026, 12, 23))).Select(s => s.Title);
        Assert.Equal(["Soon", "Later", "Idea", "Done thing"], titles);
    }
}
