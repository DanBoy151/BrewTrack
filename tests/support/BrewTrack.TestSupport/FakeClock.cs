using BrewTrack.Api.Common;

namespace BrewTrack.TestSupport;

/// <summary>A clock that only moves when a test says so.</summary>
public sealed class FakeClock(DateTimeOffset start) : IClock
{
    public FakeClock() : this(new DateTimeOffset(2026, 11, 18, 9, 0, 0, TimeSpan.Zero))
    {
    }

    public DateTimeOffset UtcNow { get; private set; } = start;

    public void Advance(TimeSpan by) => UtcNow += by;

    public void Set(DateTimeOffset value) => UtcNow = value;
}
