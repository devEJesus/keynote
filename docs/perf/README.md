# Measuring speed and memory

The numbers that matter are those of the NativeAOT release build, with a lot of notes in it. Three small scripts:

1. **Publish** the way the release does (from PowerShell; the Visual Studio `vswhere` must be on the PATH):

   ```powershell
   dotnet publish NetNote/NetNote.csproj -c Release -r win-x64 -p:PublishAot=true -o out
   ```

2. **A heavy data folder**: start `out\NetNote.exe` once with `NETNOTE_DATA` pointing at an empty folder (this creates the
   database), close it, then fill it with 2,000 pages and 42,000 blocks (one page has 3,000 blocks):

   ```
   python docs/perf/seed.py <folder>/netnote.db
   ```

   To open the big page at start, put its id (printed by the script) in `<folder>/settings.json`:
   `{ "LastPageId": "<id>" }`.

3. **Measure**:

   ```powershell
   docs/perf/measure.ps1 -Exe out\NetNote.exe -Data <folder>   # time until the window exists; memory once settled
   docs/perf/stress.ps1  -Exe out\NetNote.exe -Data <folder> -Label light   # idle CPU, 120 resizes, 200 scroll steps, memory after
   ```

Look at **private bytes** (what Task Manager calls "Memory"), not only the working set. The in-process tests of the
managed heap are `NETNOTE_PERF=1 dotnet test NetNote.UiTests -c Release --filter PerfTests` (keystroke, open, undo timings and
"memory doesn't grow with every page visited").

## Measured (this machine, Windows 11)

| | before | now |
|---|---|---|
| Empty notes: memory (private) | 102 MB | 32 MB |
| Heavy notes, big page open: memory (private) | 177 MB | 78 MB |
| After resizing and scrolling | 315-348 MB | 109 MB |
| Window shown after | ~260 ms | ~105 ms |
| Threads | 59 | 11 |
| Release folder (installer and updates) | 284 MB | 53 MB |

What changed: the window is drawn by the processor ("Light" graphics, Settings > Performance) instead of the graphics card's
drivers; a page that is left is freed (the block list kept every block of every page opened); the debug symbols are left out of the
release.
