using NetNote.Core.Enums;

namespace NetNote.Core.Models;

public sealed record Block(
    Guid Id,
    Guid PageId,
    Guid? ParentBlockId,
    BlockType Type,
    string Content,
    BlockProps Props,
    string SortKey,
    string DeviceId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? DeletedAt)
{
    public bool IsDeleted => DeletedAt is not null;
};
