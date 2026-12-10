namespace NetNote.Core.Models;

/// <summary>Where a block sits: under which parent (null = top level), and its order among siblings.</summary>
public sealed record BlockPosition(Guid Id, Guid? ParentBlockId, string SortKey);
