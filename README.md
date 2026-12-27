<p align="center"><img src="NetNote/Assets/netnote.png" width="96" alt="NetNote icon"></p>

<h1 align="center">NetNote</h1>

<p align="center">A fast, local-first notes app for Windows, in the spirit of Notion: pages, blocks, tasks and time,
all stored on your machine.</p>

![NetNote](docs/screenshot.png)

## Why NetNote

- **Local-first.** Everything lives in one SQLite file on your computer. It works offline, opens instantly,
  and backs itself up every day.
- **Fast on big pages.** A custom virtualizing panel keeps a 3,000-block page smooth: opening it takes
  about 0.2 s, and typing never makes the page jump.
- **Native.** Built with .NET 10 and Avalonia, compiled ahead of time (NativeAOT) into one `.exe`. No runtime
  to install, no browser inside.
- **Your data stays readable.** Export any page, or everything, to Markdown. Import Markdown folders and
  Notion exports.

## Features

**Writing**
- Blocks: text, headings, lists, to-dos, quotes, callouts, toggles, code (with highlighting), dividers,
  images, tables
- Markdown shortcuts as you type (`# `, `- `, `[] `, `> `, `---`, ` ``` `) and inline formatting
  (**Ctrl+B**, *Ctrl+I*, `Ctrl+E`, ~~Ctrl+Shift+X~~)
- Nest blocks with Tab, drag them with the handle, select several (Esc, Shift+arrows, Shift+click)
- Undo and redo for everything; paste Markdown or images
- Links between pages (`[[`) with backlinks, find in page (Ctrl+F), search everything (Ctrl+K)

**Tables**
- Formulas like a spreadsheet: `=B2*C2`, `=SUM(D2:D10)`, `AVERAGE`, `MIN`, `MAX`, `COUNT`, `ROUND`, `ABS`
- Sort by a column

**Tasks and time**
- Due dates in to-dos (`@today`, `@fri`, `@2027-01-15`) and a tasks view of every to-do (Ctrl+T)
- A daily Journal page (Ctrl+D) showing what's due that day
- Time tracking per page, with totals per project, a weekly report and CSV export

**Organizing**
- Page tree with favorites and icons, templates, page history (restore any earlier version), trash

Press **Ctrl+/** or **F1** in the app for every keyboard shortcut.

## Install

Download `NetNote-win-Setup.exe` from the [latest release](../../releases/latest) and run it. NetNote updates
itself: when a new version is out, a "Restart" button appears in the sidebar.

Your notes are in `%LOCALAPPDATA%\NetNote` (the database, images, and daily backups). Set the `NETNOTE_DATA` environment variable to a folder to use that one instead (to try the app on a copy, or to keep your notes elsewhere).

## Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet run --project NetNote                # run the app
dotnet test NetNote.Tests                   # services and data (temp SQLite databases)
dotnet test NetNote.UiTests                 # the real UI, headless
```

A native build (needs the "Desktop development with C++" workload of Visual Studio or its Build Tools):

```powershell
dotnet publish NetNote -c Release -r win-x64 -p:PublishAot=true -o publish
```

Performance checks on a large database (2,000 pages, a 3,000-block page) with time budgets:

```powershell
$env:NETNOTE_PERF = "1"; dotnet test NetNote.UiTests -c Release --filter "FullyQualifiedName~Perf"
```

## Releasing

Push a version tag; the GitHub workflow tests, builds the native app, and publishes the installer and update
files as a release:

```powershell
git tag v0.2.0
git push origin v0.2.0
```

## Project layout

| Project | What's in it |
|---|---|
| `NetNote` | The app: Avalonia views, ViewModels (CommunityToolkit.Mvvm), dialogs, updates |
| `NetNote.Core` | Models and business rules (services), Markdown reading and writing, formulas, no UI |
| `NetNote.Data` | SQLite storage with Dapper.AOT: repositories, migrations, the change log (for sync later) |
| `NetNote.Tests` | Tests of the services and data against real temporary databases |
| `NetNote.UiTests` | The real window driven by key presses, headless; performance tests |

Built with open-source components only: Avalonia, CommunityToolkit.Mvvm, Microsoft.Data.Sqlite, Dapper,
SkiaSharp, Velopack.
