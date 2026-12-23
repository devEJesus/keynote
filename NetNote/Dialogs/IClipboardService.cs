namespace NetNote.Dialogs;

/// <summary>The system clipboard, for ViewModels (the implementation needs a window).</summary>
public interface IClipboardService
{
    Task SetTextAsync(string text);

    Task<string?> GetTextAsync();

    /// <summary>
    /// An image on the clipboard, as a local file: a copied image file as is, or a copied picture
    /// (e.g. a screenshot) saved to a temp PNG. <c>IsTemporary</c>: the caller deletes it when done.
    /// </summary>
    Task<(string Path, bool IsTemporary)?> GetImageFileAsync();
}
