namespace NetNote.Core.Models;

/// <summary>A search hit: a page title or a block's text.</summary>
/// <param name="PageId">The page to open.</param>
/// <param name="BlockId">The matching block; null when the page title matched.</param>
/// <param name="PageTitle">Title of the page, to show with the hit.</param>
/// <param name="Snippet">The matching text, shortened around the match.</param>
public sealed record SearchResult(Guid PageId, Guid? BlockId, string PageTitle, string Snippet);
