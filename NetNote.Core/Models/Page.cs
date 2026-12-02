namespace NetNote.Core.Models;

public sealed record Page(
    Guid Id,
    Guid? ParentId,
    string Title,
    string SortKey,
    string DeviceId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? DeletedAt)
{
    public bool IsDeleted => DeletedAt is not null;
};