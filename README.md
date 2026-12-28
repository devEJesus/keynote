<p align="center"><img src="NetNote/Assets/netnote.png" width="96" alt="NetNote icon"></p>

<h1 align="center">NetNote</h1>

<p align="center">A fast, local-first notes app for Windows, in the spirit of Notion: pages, blocks, tables, tasks and time,
all stored on your computer. Small, quick, and yours.</p>

![NetNote](docs/screenshot.png)

<p align="center">
  <img src="docs/screenshot-dark.png" width="49%" alt="NetNote in dark mode">
  <img src="docs/screenshot-projects.png" width="49%" alt="The projects page">
</p>

## Why NetNote

- **Light.** One native `.exe` (.NET 10 and Avalonia, compiled ahead of time): no runtime to install and no browser
  inside. It opens in about a tenth of a second and uses roughly **30 MB** of memory with a fresh notebook and
  **80 MB** with 2,000 pages and 40,000 blocks. See [how it is measured](docs/perf/README.md).
- **Local-first.** Everything is in one SQLite file on your computer. No account, no cloud. It works offline and
  backs itself up every day. The only thing it does on the network is check GitHub for updates.
- **Fast on big pages.** A custom virtualizing panel keeps a 3,000-block page smooth; typing never makes the page jump.
- **Your data stays yours.** Export a page, or everything, to Markdown. Import Markdown folders and Notion exports.

## What it does

**Writing**
- Blocks: text, headings, lists, to-dos, quotes, callouts, toggles, code (with highlighting), dividers, images, tables.
- A page icon and a **cover**: a gradient, or your own picture.
- **Colour** and highlight for text; callouts in six kinds (tip, info, note, success, warning, danger) and nine colours.
  Settings has a calm or vivid switch for all content colours.
- Hover a block for a **+** (add a block below) and a grip: drag it to move, or click it for the block menu (turn into,
  duplicate, move, delete).
- The `/` menu with icons, Markdown shortcuts as you type (`# `, `- `, `[] `, `> `, `---`, ` ``` `), and a toolbar when
  you select text. `[[` and `@` link to pages.
- Nest blocks with Tab, select several (Esc, Shift+arrows, Shift+click), undo and redo everything, paste Markdown or images.
- Find in page (Ctrl+F), search everything (Ctrl+K), backlinks.

**Tables**
- Spreadsheet formulas: `=B2*C2`, `=SUM(D2:D10)`, `AVERAGE`, `MIN`, `MAX`, `COUNT`, `ROUND`, `IF` and more. Excel-style keys,
  and clicking a cell while writing a formula puts its name in.
- Columns look like what they hold: checkboxes, dates, tags, numbers.
- Resize columns by dragging their edge, keep the header in view while scrolling, sort by any column.

**Tasks, time and projects**
- Due dates in to-dos (`@today`, `@fri`, `@2027-01-15`), a tasks view of every to-do (Ctrl+T), and a daily Journal page (Ctrl+D).
- A timer in the top bar: pause, a note per session, and a question when you come back from being idle or from sleep.
  Time reports per week and per project, with CSV export.
- A **Projects** page (Ctrl+P): status, deadline and budget against the time spent.

**Organizing**
- A page tree with favorites, icons, templates, page history (restore any earlier version) and a trash.
- **Quick note:** press **Ctrl+Alt+Space** in any program to jot a line into today's page.

**Make it yours** (Settings, Ctrl+,)
- Themes (Default, Paper, Nord, High contrast), light, dark or follow Windows, accent colours, editor font, text size and page width.
- Backups (daily or weekly, how many to keep), what to open at start, and *Graphics* (see below).

Press **Ctrl+/** or **F1** in the app for every keyboard shortcut.

## Install

Download `NetNote-win-Setup.exe` from the [latest release](../../releases/latest) and run it. (There is also a portable
`.zip`.) NetNote updates itself: when a new version is out, a "Restart" button appears in the sidebar.

The installer is not code-signed yet, so Windows may say "Windows protected your PC": choose **More info**, then **Run anyway**.

Your notes are in `%LOCALAPPDATA%\NetNote` (the database, images and daily backups). Set the `NETNOTE_DATA` environment variable
to a folder to use that one instead, to try the app on a copy of your notes or to keep them somewhere else.

*Graphics.* By default the window is drawn by the processor, which uses far less memory than drawing with the graphics card.
On a very large or high-resolution screen you can switch to **Smooth** in Settings > Performance (it applies at the next start).

## Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet run --project NetNote                # run the app
dotnet test NetNote.Tests                   # services and data (temporary SQLite databases)
dotnet test NetNote.UiTests                 # the real UI, headless
```

A native build needs the "Desktop development with C++" workload of Visual Studio or its Build Tools:

```powershell
dotnet publish NetNote -c Release -r win-x64 -p:PublishAot=true -o publish
```

Speed and memory are checked on a large database (2,000 pages, a 3,000-block page) with time budgets, and a test makes sure
a page you leave is freed from memory:

```powershell
$env:NETNOTE_PERF = "1"; dotnet test NetNote.UiTests -c Release --filter "FullyQualifiedName~Perf"
```

[docs/perf](docs/perf) has the scripts that measure the real native build (start-up time, memory, a resize and scroll stress).

## Releasing

Write the notes in `docs/releases/<version>.md`, then push a version tag. The GitHub workflow runs the tests, builds the
native app, and publishes the installer, the portable zip and the update files as a release (the notes become its description):

```powershell
git tag v0.2.0
git push origin v0.2.0
```

## Project layout

| Project | What's in it |
|---|---|
| `NetNote` | The app: Avalonia views, ViewModels (CommunityToolkit.Mvvm), behaviors, dialogs, updates |
| `NetNote.Core` | Models and business rules (services), Markdown reading and writing, formulas; no UI |
| `NetNote.Data` | SQLite storage with Dapper.AOT: repositories, migrations, the change log (for sync later) |
| `NetNote.Tests` | Tests of the services and data against real temporary databases |
| `NetNote.UiTests` | The real window driven by key presses and the mouse, headless; performance tests |

Built with open-source components only: Avalonia, CommunityToolkit.Mvvm, Microsoft.Data.Sqlite, Dapper, SkiaSharp, Velopack.
