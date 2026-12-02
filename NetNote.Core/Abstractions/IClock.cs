namespace NetNote.Core.Abstractions;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}