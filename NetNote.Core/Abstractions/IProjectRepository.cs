using NetNote.Core.Models;

namespace NetNote.Core.Abstractions;

public interface IProjectRepository
{
    /// <summary>The project of a page, including a removed one (DeletedAt set). Null if it never was one.</summary>
    Task<Project?> GetAsync(Guid pageId, CancellationToken ct = default);

    /// <summary>Projects (not removed) whose page isn't deleted, with the page's title and icon.</summary>
    Task<IReadOnlyList<(Project Project, string Title, string? Icon)>> GetAllAsync(CancellationToken ct = default);

    /// <summary>Saves a project (new or changed) and records what changed.</summary>
    Task SaveAsync(Project project, CancellationToken ct = default);
}
