using NetNote.Core.Services;
using NetNote.Dialogs;

namespace NetNote.ViewModels;

/// <summary>The export steps shared by the sidebar (one page) and the settings menu (all pages).</summary>
internal static class ExportFlow
{
    /// <summary>Asks for a folder, exports into a new folder inside it, then shows the result in Explorer.</summary>
    public static async Task RunAsync(ExportService export, IDialogService dialogs, Guid? pageId)
    {
        var target = await dialogs.PickFolderAsync("Export to Markdown: choose a folder");
        if (target is null)
            return; // cancelled

        // Many files to write: off the UI thread
        var exported = await Task.Run(() => export.ExportAsync(pageId, target));
        await dialogs.OpenFolderAsync(exported);
    }
}
