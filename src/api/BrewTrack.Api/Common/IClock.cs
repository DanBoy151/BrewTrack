namespace BrewTrack.Api.Common;

/// <summary>Source of "now". Everything time-dependent uses this so tests never read the real clock.</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
