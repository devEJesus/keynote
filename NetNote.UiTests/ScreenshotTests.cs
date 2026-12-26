using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using NetNote.Core.Enums;
using NetNote.Core.Import;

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

        var markdown = """
            ## Goals

            Ship the **first public version** before the end of the month, and keep the app _fast_.

            - [ ] Finish the onboarding page
            - [ ] Record the demo video
            - [x] Pick the release date

            <aside>
            💡 Keep each release small: easier to test, easier to roll back.
            </aside>

            | Task | Hours | Rate | Cost |
            | --- | --- | --- | --- |
            | Design | 6 | 40 | =B2*C2 |
            | Build | 14 | 40 | =B3*C3 |
            | Total | =SUM(B2:B3) |  | =SUM(D2:D3) |

            ```csharp
            var total = entries.Sum(e => e.Duration(now));
            ```
            """;
        await app.Db.Blocks.InsertParsedAsync(page.Id, null, MarkdownReader.Read(markdown));
        var todos = (await app.Db.Blocks.GetByPageAsync(page.Id)).Where(b => b.Type == BlockType.Todo).ToList();
        await app.Db.Blocks.SetDueAsync(todos[0].Id, DateOnly.FromDateTime(DateTime.Now).AddDays(1));
        var code = (await app.Db.Blocks.GetByPageAsync(page.Id)).Single(b => b.Type == BlockType.Code);
        await app.Db.Blocks.SetCodeLanguageAsync(code.Id, "csharp");

        await app.Main.Sidebar.LoadCommand.ExecuteAsync(null);
        await app.Main.Sidebar.RevealAsync(page.Id);
        await app.WaitUntilAsync(() => app.Main.Editor is { LoadCommand.IsRunning: false, Blocks.Count: > 0 });
        await app.SettleAsync();
        await app.SettleAsync();

        var folder = target == "1" ? Path.Combine(FindRepository(), "docs") : Path.Combine(target, "docs");
        Directory.CreateDirectory(folder);
        app.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "screenshot.png"));

        // The same in dark mode
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        await app.SettleAsync();
        app.Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, "screenshot-dark.png"));
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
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
