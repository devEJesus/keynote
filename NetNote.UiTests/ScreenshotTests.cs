using Avalonia.Media.Imaging;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using NetNote.Core.Enums;
using NetNote.Core.Import;
using NetNote.Core.Models;

namespace NetNote.UiTests;

/// <summary>
/// Renders the real window with a sample page into docs/screenshot.png, for the README.
/// Only with NETNOTE_SCREENSHOT=1 (set to the repository folder's path or "1" for the default).
/// </summary>
public class ScreenshotTests
{
    [AvaloniaFact]
    public async Task Capture()
    {
        if (Environment.GetEnvironmentVariable("NETNOTE_SCREENSHOT") is not { Length: > 0 } target)
            return;

        await using var app = await AppUnderTest.StartAsync();
        app.Window.Width = 1200;
        app.Window.Height = 780;

        // A few pages for the sidebar
        var work = (await app.Db.Pages.CreateAsync("Work", null))!;
        await app.Db.Pages.CreateAsync("Meeting notes", work.Id);
        await app.Db.Pages.CreateAsync("Reading list", null);
        var page = (await app.Db.Pages.CreateAsync("Product launch", work.Id))!;
        await app.Db.Pages.SetIconAsync(page.Id, "🚀");
        await app.Db.Pages.SetCoverAsync(page.Id, Covers.Gradient("sunrise"));

        var markdown = """
            ## Goals

            Ship the **first public version** before the end of the <mark class="nn-yellow">month</mark>, and keep the app <span class="nn-blue">fast</span>.

            - [ ] Finish the onboarding page
            - [ ] Record the demo video
            - [x] Pick the release date

            <aside>
            💡 Keep each release small: easier to test, easier to roll back.
            </aside>

            <aside>
            ⚠️ Freeze the build on Friday: nothing new after that.
            </aside>

            | Task | Hours | Rate | Cost | Status |
            | --- | --- | --- | --- | --- |
            | Design | 6 | $40 | =B2*C2 | Done |
            | Build | 14 | $40 | =B3*C3 | Open |
            | Test | 8 | $40 | =B4*C4 | Open |
            | Total | =SUM(B2:B4) |  | =SUM(D2:D4) |  |
            """;
        await app.Db.Blocks.InsertParsedAsync(page.Id, null, MarkdownReader.Read(markdown));
        var todos = (await app.Db.Blocks.GetByPageAsync(page.Id)).Where(b => b.Type == BlockType.Todo).ToList();
        await app.Db.Blocks.SetDueAsync(todos[0].Id, DateOnly.FromDateTime(DateTime.Now).AddDays(1));

        // Projects: this page, and two more for the projects view
        var today = DateOnly.FromDateTime(DateTime.Now);
        var launch = await app.Db.Projects.MarkAsync(page.Id);
        launch = await app.Db.Projects.SetDeadlineAsync(launch, today.AddDays(9));
        await app.Db.Projects.SetBudgetAsync(launch, TimeSpan.FromHours(40));
        var now = DateTimeOffset.Now;
        await app.Db.Time.AddEntryAsync(page.Id, now.AddDays(-8), now.AddDays(-8).AddHours(9));
        await app.Db.Time.AddEntryAsync(page.Id, now.AddHours(-4), now.AddHours(-1).AddMinutes(-15));

        var site = (await app.Db.Pages.CreateAsync("Website refresh", work.Id))!;
        await app.Db.Blocks.InsertParsedAsync(site.Id, null, MarkdownReader.Read("- [x] Audit pages\n- [x] New colours\n- [ ] Rewrite home page\n- [ ] Launch"));
        var siteTodos = (await app.Db.Blocks.GetByPageAsync(site.Id)).Where(b => b.Type == BlockType.Todo).ToList();
        await app.Db.Blocks.SetDueAsync(siteTodos[2].Id, today.AddDays(-2));
        var siteProject = await app.Db.Projects.MarkAsync(site.Id);
        await app.Db.Projects.SetDeadlineAsync(siteProject, today.AddDays(-1));
        await app.Db.Time.AddEntryAsync(site.Id, now.AddDays(-20), now.AddDays(-20).AddHours(14));

        var garden = (await app.Db.Pages.CreateAsync("Garden shed", null))!;
        await app.Db.Projects.SetStatusAsync(await app.Db.Projects.MarkAsync(garden.Id), ProjectStatus.Planned);

        await app.Main.Sidebar.LoadCommand.ExecuteAsync(null);
        await app.Main.Sidebar.RevealAsync(page.Id);
        await app.WaitUntilAsync(() => app.Main.Editor is { LoadCommand.IsRunning: false, Blocks.Count: > 0 });
        await app.SettleAsync();
        await app.SettleAsync();

        var folder = target == "1" ? Path.Combine(FindRepository(), "docs") : Path.Combine(target, "docs");
        Directory.CreateDirectory(folder);
        app.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "screenshot.png"), PngBitmapEncoderOptions.Default);

        // The same in dark mode
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        await app.SettleAsync();
        app.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "screenshot-dark.png"), PngBitmapEncoderOptions.Default);
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;

        // The projects view
        await app.Main.ShowProjectsCommand.ExecuteAsync(null);
        await app.SettleAsync();
        await app.SettleAsync();
        app.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "screenshot-projects.png"), PngBitmapEncoderOptions.Default);

        // Other views, only when asked for (to review their look): NETNOTE_SCREENSHOT_ALL=1
        if (Environment.GetEnvironmentVariable("NETNOTE_SCREENSHOT_ALL") is not { Length: > 0 })
            return;

        await app.Main.ShowTasksCommand.ExecuteAsync(null);
        await app.SettleAsync();
        app.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "screenshot-tasks.png"), PngBitmapEncoderOptions.Default);

        await app.Main.Sidebar.RevealAsync(page.Id);
        app.Main.Search.OpenCommand.Execute(null);
        await app.SettleAsync();
        app.Main.Search.Query = "launch";
        await app.WaitUntilAsync(() => app.Main.Search.Results.Count > 0);
        await app.SettleAsync();
        app.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "screenshot-search.png"), PngBitmapEncoderOptions.Default);
        app.Main.Search.CloseCommand.Execute(null);

        app.Main.Shortcuts.ToggleCommand.Execute(null);
        await app.SettleAsync();
        app.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "screenshot-shortcuts.png"), PngBitmapEncoderOptions.Default);
        app.Main.Shortcuts.ToggleCommand.Execute(null);

        app.Main.ShowSettingsCommand.Execute(null);
        await app.SettleAsync();
        app.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "screenshot-settings.png"), PngBitmapEncoderOptions.Default);

        // The page in two other themes (the real theme service; the defaults again afterwards)
        var theme = new NetNote.Settings.ThemeService();
        try
        {
            app.Main.Sidebar.OnPageClicked(); // back to the page, as a click in the sidebar does
            await app.SettleAsync();
            theme.Apply(new NetNote.Settings.AppSettings
            {
                Theme = NetNote.Settings.AppTheme.Light, Preset = NetNote.Settings.ThemePreset.Paper,
                Accent = NetNote.Settings.AccentColor.Amber, Font = NetNote.Settings.EditorFont.Serif
            });
            await app.SettleAsync();
            app.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "screenshot-paper.png"), PngBitmapEncoderOptions.Default);

            theme.Apply(new NetNote.Settings.AppSettings
            {
                Theme = NetNote.Settings.AppTheme.Dark, Preset = NetNote.Settings.ThemePreset.Nord, Accent = NetNote.Settings.AccentColor.Blue
            });
            await app.SettleAsync();
            app.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "screenshot-nord.png"), PngBitmapEncoderOptions.Default);
        }
        finally
        {
            theme.Apply(new NetNote.Settings.AppSettings());
            Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
        }
    }

    private static string FindRepository()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "NetNote.sln")))
                return dir.FullName;
        }

        throw new DirectoryNotFoundException("NetNote.sln not found above the test folder.");
    }
}
