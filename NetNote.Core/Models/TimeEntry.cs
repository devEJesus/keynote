namespace NetNote.Core.Models;

/// <summary>One period of work on a page: from start to stop (EndedAt is null while the timer runs).</summary>
public sealed record TimeEntry(
    Guid Id,
    Guid PageId,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    string DeviceId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? DeletedAt,
    string? Note = null)  // what was done in this period (asked when the timer stops)
{
    public bool IsRunning => EndedAt is null;

    public bool IsDeleted => DeletedAt is not null;

    /// <summary>How long it lasted; a running entry counts up to <paramref name="now"/>.</summary>
    public TimeSpan Duration(DateTimeOffset now) => (EndedAt ?? now) - StartedAt;
}

/// <summary>Time spent on a page in some period, for reports.</summary>
public sealed record PageTime(Guid PageId, string Title, string? Icon, TimeSpan Time);
