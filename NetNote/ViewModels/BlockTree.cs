using NetNote.Core.Models;

namespace NetNote.ViewModels;

/// <summary>Turns a page's block tree into the flat list the editor shows: document order plus a depth.</summary>
public static class BlockTree
{
    /// <param name="blocks">The page's blocks, ordered by sort key (as the service returns them).</param>
    public static IReadOnlyList<(Block Block, int Depth)> Flatten(IReadOnlyList<Block> blocks)
    {
        var ids = blocks.Select(b => b.Id).ToHashSet();

        // A block whose parent isn't there (e.g. deleted on its own before nested deletes existed) is shown
        // at the top level rather than hidden
        var children = blocks.ToLookup(b => b.ParentBlockId is { } parentId && ids.Contains(parentId) ? b.ParentBlockId : null);

        var flat = new List<(Block, int)>(blocks.Count);
        Add(null, 0);
        return flat;

        void Add(Guid? parentId, int depth)
        {
            foreach (var block in children[parentId])
            {
                flat.Add((block, depth));
                Add(block.Id, depth + 1);
            }
        }
    }
}
