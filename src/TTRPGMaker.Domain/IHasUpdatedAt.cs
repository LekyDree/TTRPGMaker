namespace TTRPGMaker.Domain;

/// <summary>
/// Implemented by entities that track when they were last modified.
/// <see cref="Data.TTRPGMakerDbContext"/> automatically sets
/// <see cref="UpdatedAt"/> to the current time on every save for any
/// changed entity that implements this - callers don't need to set it
/// themselves.
/// </summary>
public interface IHasUpdatedAt
{
    DateTimeOffset UpdatedAt { get; set; }
}
