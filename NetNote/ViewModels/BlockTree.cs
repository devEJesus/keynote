using NetNote.Core.Models;

namespace NetNote.ViewModels;

/// <summary>Turns a page's block tree into the flat list the editor shows: document order plus a depth.</summary>
public static class BlockTree
{
    /// <param name="blocks">The page's blocks, ordered by sort key (as the service returns them).</param>
    public static IReadOnlyList<(Block Block, int Depth)> Flatten(IReadOnlyList<Block> blocks) =>
        Flatten(blocks, b => b.Id, b => b.ParentBlockId);

    /// <param name="positions">The page's block positions, ordered by sort key.</param>
    public static IReadOnlyList<(BlockPosition Block, int Depth)> Flatten(IReadOnlyList<BlockPosition> positions) =>
        Flatten(positions, p => p.Id, p => p.ParentBlockId);

    private static IReadOnlyList<(T, int)> Flatten<T>(IReadOnlyList<T> items, Func<T, Guid> id, Func<T, Guid?> parentOf)
    {
        var ids = items.Select(id).ToHashSet();

        // A block whose parent isn't there (e.g. deleted on its own before nested deletes existed) is shown
        // at the top level rather than hidden
        var children = items.ToLookup(item => parentOf(item) is { } parentId && ids.Contains(parentId) ? parentOf(item) : null);

        var flat = new List<(T, int)>(items.Count);
        Add(null, 0);
        return flat;

        void Add(Guid? parentId, int depth)
        {
            foreach (var item in children[parentId])
            {
                flat.Add((item, depth));
                Add(id(item), depth + 1);
            }
        }
    }
}
