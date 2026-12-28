namespace NetNote.Core.Models;

public sealed record Page(
    Guid Id,
    Guid? ParentId,
    string Title,
    string SortKey,
    string DeviceId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? DeletedAt,
    string? Icon = null,      // an emoji shown before the title; null = none
    bool IsFavorite = false,  // pinned to the Favorites list in the sidebar
    string? Cover = null)     // the banner over the title (see Covers); null = none
{
    public bool IsDeleted => DeletedAt is not null;
};