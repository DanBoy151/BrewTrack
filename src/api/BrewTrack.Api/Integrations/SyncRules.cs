using BrewTrack.Api.Common;

namespace BrewTrack.Api.Integrations;

/// <summary>
/// Counts calls to an outside service over a rolling hour (decision from the spike: Brewfather does not say how many
/// calls remain, so BrewTrack counts its own). It also remembers a "do not call before" time from a 429 and its
/// <c>Retry-After</c>. The clock is injected so the tests can move time.
/// </summary>
public sealed class RollingHourLimiter(IClock clock, int ceiling)
{
    private readonly Queue<DateTimeOffset> _calls = new();
    private readonly object _lock = new();
    private DateTimeOffset _blockedUntil = DateTimeOffset.MinValue;

    public int Ceiling { get; } = ceiling;

    /// <summary>Calls made in the last hour.</summary>
    public int Used
    {
        get
        {
            lock (_lock)
            {
                Expire();
                return _calls.Count;
            }
        }
    }

    public int Remaining => Math.Max(0, Ceiling - Used);

    /// <summary>When a 429 asked BrewTrack to wait until, or null when nothing is blocking.</summary>
    public DateTimeOffset? BlockedUntil
    {
        get
        {
            lock (_lock) return _blockedUntil > clock.UtcNow ? _blockedUntil : null;
        }
    }

    /// <summary>Whether a run that needs this many calls fits under the ceiling now, and is not blocked.</summary>
    public bool CanAfford(int calls)
    {
        lock (_lock)
        {
            Expire();
            return _blockedUntil <= clock.UtcNow && _calls.Count + calls <= Ceiling;
        }
    }

    /// <summary>Records one call. Returns false, recording nothing, when the ceiling is reached or a 429 is still being waited out.</summary>
    public bool TryRecord()
    {
        lock (_lock)
        {
            Expire();
            if (_blockedUntil > clock.UtcNow || _calls.Count >= Ceiling) return false;
            _calls.Enqueue(clock.UtcNow);
            return true;
        }
    }

    /// <summary>Honours a 429: nothing is called before the time <c>Retry-After</c> gives (at least one second).</summary>
    public void Block(TimeSpan retryAfter)
    {
        lock (_lock)
        {
            var until = clock.UtcNow + (retryAfter < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : retryAfter);
            if (until > _blockedUntil) _blockedUntil = until;
        }
    }

    private void Expire()
    {
        var cutoff = clock.UtcNow - TimeSpan.FromHours(1);
        while (_calls.Count > 0 && _calls.Peek() <= cutoff) _calls.Dequeue();
    }
}

/// <summary>How a provider's health changes after a sync. Pure, so every transition is tested without a database.</summary>
public static class HealthRules
{
    /// <summary>Failures in a row before a provider that has worked is called down rather than degraded.</summary>
    public const int FailuresBeforeDown = 3;

    public static ProviderHealthRow AfterSuccess(ProviderHealthRow row, DateTimeOffset at)
    {
        row.State = ProviderStates.Healthy;
        row.LastSuccessAt = at;
        row.LastAttemptAt = at;
        row.LastError = null;
        row.ConsecutiveFailures = 0;
        return row;
    }

    /// <summary>
    /// A failed sync. Bad credentials are down at once, because trying again will not help. Anything else is degraded
    /// at first and down after <see cref="FailuresBeforeDown"/> failures in a row, or straight away when the provider
    /// has never worked, since there is no cached data to show.
    /// </summary>
    public static ProviderHealthRow AfterFailure(ProviderHealthRow row, DateTimeOffset at, string error, bool credentialsRejected)
    {
        row.LastAttemptAt = at;
        row.LastError = error;
        row.ConsecutiveFailures++;
        row.State = credentialsRejected || row.LastSuccessAt is null || row.ConsecutiveFailures >= FailuresBeforeDown
            ? ProviderStates.Down
            : ProviderStates.Degraded;
        return row;
    }

    /// <summary>A sync that was not started because it would go over the call budget. That is not a failure of the provider.</summary>
    public static ProviderHealthRow AfterSkip(ProviderHealthRow row, DateTimeOffset at, string reason)
    {
        row.LastAttemptAt = at;
        row.LastError = reason;
        if (row.State == ProviderStates.Unknown) row.State = ProviderStates.Degraded;
        return row;
    }

    /// <summary>Whether the scheduler should start a sync now.</summary>
    public static bool IsDue(ProviderHealthRow? row, DateTimeOffset now, TimeSpan interval) =>
        row?.LastAttemptAt is not { } last || now - last >= interval;
}
