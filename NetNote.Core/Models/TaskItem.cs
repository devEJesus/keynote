namespace NetNote.Core.Models;

/// <summary>A to-do with the page it's on, for the tasks view.</summary>
public sealed record TaskItem(Block Block, string PageTitle, string? PageIcon)
{
    public DateOnly? Due => Formatting.DueDates.FromStorage(Block.Props.Due);
    public bool IsDone => Block.Props.Checked == true;
}
