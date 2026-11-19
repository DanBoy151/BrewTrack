using BrewTrack.Api.Integrations;
using BrewTrack.TestSupport;
using Shouldly;

namespace BrewTrack.UnitTests.Integrations;

public class RollingHourLimiterTests
{
    private readonly FakeClock _clock = new();

    private RollingHourLimiter Limiter(int ceiling) => new(_clock, ceiling);

    [Fact]
    public void Counts_calls_and_refuses_the_one_that_would_go_over_the_ceiling()
    {
        var limiter = Limiter(3);

        limiter.TryRecord().ShouldBeTrue();
        limiter.TryRecord().ShouldBeTrue();
        limiter.TryRecord().ShouldBeTrue();
        limiter.TryRecord().ShouldBeFalse();

        limiter.Used.ShouldBe(3);   // the refused call was not counted
        limiter.Remaining.ShouldBe(0);
    }

    [Fact]
    public void A_call_stops_counting_when_it_is_an_hour_old()
    {
        var limiter = Limiter(2);
        limiter.TryRecord();
        _clock.Advance(TimeSpan.FromMinutes(30));
        limiter.TryRecord();

        _clock.Advance(TimeSpan.FromMinutes(29));
        limiter.Used.ShouldBe(2);
        _clock.Advance(TimeSpan.FromMinutes(1));   // the first is exactly an hour old
        limiter.Used.ShouldBe(1);
        _clock.Advance(TimeSpan.FromMinutes(30));
        limiter.Used.ShouldBe(0);
        limiter.TryRecord().ShouldBeTrue();
    }

    [Fact]
    public void Can_afford_a_run_only_when_it_fits_in_what_is_left()
    {
        var limiter = Limiter(10);
        for (var i = 0; i < 4; i++) limiter.TryRecord();

        limiter.CanAfford(6).ShouldBeTrue();
        limiter.CanAfford(7).ShouldBeFalse();
        limiter.CanAfford(0).ShouldBeTrue();
    }

    [Fact]
    public void A_429_blocks_every_call_until_retry_after_has_passed()
    {
        var limiter = Limiter(100);

        limiter.Block(TimeSpan.FromSeconds(90));

        limiter.TryRecord().ShouldBeFalse();
        limiter.CanAfford(1).ShouldBeFalse();
        limiter.BlockedUntil.ShouldBe(_clock.UtcNow.AddSeconds(90));
        _clock.Advance(TimeSpan.FromSeconds(89));
        limiter.TryRecord().ShouldBeFalse();
        _clock.Advance(TimeSpan.FromSeconds(1));
        limiter.TryRecord().ShouldBeTrue();
        limiter.BlockedUntil.ShouldBeNull();
    }

    [Fact]
    public void A_shorter_retry_after_never_shortens_a_longer_wait_and_a_zero_still_waits_a_second()
    {
        var limiter = Limiter(100);

        limiter.Block(TimeSpan.FromMinutes(5));
        limiter.Block(TimeSpan.FromSeconds(10));
        limiter.BlockedUntil.ShouldBe(_clock.UtcNow.AddMinutes(5));

        var other = Limiter(100);
        other.Block(TimeSpan.Zero);
        other.BlockedUntil.ShouldBe(_clock.UtcNow.AddSeconds(1));
    }
}

public class HealthRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);

    private static ProviderHealthRow Row(string state = ProviderStates.Unknown, DateTimeOffset? lastSuccess = null, int failures = 0) =>
        new() { ProviderId = "brewfather", State = state, LastSuccessAt = lastSuccess, ConsecutiveFailures = failures };

    [Fact]
    public void A_success_is_healthy_and_clears_the_error_and_the_failure_count()
    {
        var row = Row(ProviderStates.Down, Now.AddDays(-1), failures: 5);
        row.LastError = "Brewfather could not be reached.";

        HealthRules.AfterSuccess(row, Now);

        (row.State, row.LastError, row.ConsecutiveFailures, row.LastSuccessAt, row.LastAttemptAt).ShouldBe((ProviderStates.Healthy, null, 0, Now, Now));
    }

    [Fact]
    public void A_first_failure_after_a_success_is_degraded_and_the_cached_data_is_still_shown()
    {
        var row = HealthRules.AfterFailure(Row(ProviderStates.Healthy, Now.AddHours(-3)), Now, "Brewfather answered 503.", credentialsRejected: false);

        row.State.ShouldBe(ProviderStates.Degraded);
        row.LastError.ShouldBe("Brewfather answered 503.");
        row.LastSuccessAt.ShouldBe(Now.AddHours(-3));   // a failure never moves the last success
    }

    [Fact]
    public void Failures_in_a_row_make_it_down_at_the_third()
    {
        var row = Row(ProviderStates.Healthy, Now.AddHours(-3));

        HealthRules.AfterFailure(row, Now, "x", false);
        HealthRules.AfterFailure(row, Now, "x", false);
        row.State.ShouldBe(ProviderStates.Degraded);
        HealthRules.AfterFailure(row, Now, "x", false);

        row.State.ShouldBe(ProviderStates.Down);
        row.ConsecutiveFailures.ShouldBe(HealthRules.FailuresBeforeDown);
    }

    [Fact]
    public void Rejected_credentials_are_down_at_once_because_trying_again_will_not_help()
    {
        HealthRules.AfterFailure(Row(ProviderStates.Healthy, Now.AddHours(-1)), Now, "refused", credentialsRejected: true).State.ShouldBe(ProviderStates.Down);
    }

    [Fact]
    public void A_provider_that_has_never_worked_is_down_at_the_first_failure_since_there_is_nothing_to_show()
    {
        HealthRules.AfterFailure(Row(), Now, "x", false).State.ShouldBe(ProviderStates.Down);
    }

    [Fact]
    public void A_success_after_failures_recovers_it_fully()
    {
        var row = Row(ProviderStates.Healthy, Now.AddHours(-9));
        for (var i = 0; i < 4; i++) HealthRules.AfterFailure(row, Now, "x", false);
        row.State.ShouldBe(ProviderStates.Down);

        HealthRules.AfterSuccess(row, Now.AddMinutes(5));

        row.State.ShouldBe(ProviderStates.Healthy);
        row.ConsecutiveFailures.ShouldBe(0);
    }

    [Fact]
    public void A_skipped_sync_is_not_a_failure_of_the_provider()
    {
        var row = Row(ProviderStates.Healthy, Now.AddHours(-3));

        HealthRules.AfterSkip(row, Now, "Only 2 calls are left this hour.");

        row.State.ShouldBe(ProviderStates.Healthy);
        row.ConsecutiveFailures.ShouldBe(0);
        row.LastAttemptAt.ShouldBe(Now);
        row.LastError.ShouldBe("Only 2 calls are left this hour.");
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(179, false)]
    [InlineData(180, true)]
    [InlineData(500, true)]
    public void A_sync_is_due_when_the_interval_has_passed_since_the_last_attempt(int? minutesAgo, bool due)
    {
        var row = minutesAgo is { } m ? new ProviderHealthRow { ProviderId = "brewfather", LastAttemptAt = Now.AddMinutes(-m) } : null;

        HealthRules.IsDue(row, Now, TimeSpan.FromMinutes(180)).ShouldBe(due);
    }

    [Fact]
    public void A_provider_with_a_row_but_no_attempt_yet_is_due()
    {
        HealthRules.IsDue(new ProviderHealthRow { ProviderId = "brewfather" }, Now, TimeSpan.FromMinutes(180)).ShouldBeTrue();
    }
}
