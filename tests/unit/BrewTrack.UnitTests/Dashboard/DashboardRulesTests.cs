using BrewTrack.Api.Dashboard;
using BrewTrack.Api.Kegs;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace BrewTrack.UnitTests.Dashboard;

public class DashboardRulesTests
{
    private static readonly DateOnly Monday = new(2026, 11, 16);   // ISO week 47

    [Fact]
    public void The_calendar_window_is_this_week_and_the_next_four()
    {
        var (from, to) = DashboardRules.CalendarRange(Monday);

        from.ShouldBe(Monday);
        to.ShouldBe(new DateOnly(2026, 12, 14));   // the Monday of the fifth week, inclusive
        (((to.DayNumber - from.DayNumber) / 7) + 1).ShouldBe(5);
    }

    [Fact]
    public void The_calendar_window_crosses_a_year_end_without_trouble()
    {
        var (from, to) = DashboardRules.CalendarRange(new DateOnly(2026, 12, 28));   // 2026-W53

        from.ShouldBe(new DateOnly(2026, 12, 28));
        to.ShouldBe(new DateOnly(2027, 1, 25));
    }

    [Fact]
    public void The_deadline_window_starts_today_and_covers_sixty_days_inclusive()
    {
        var today = new DateOnly(2026, 11, 20);
        var (from, toExclusive) = DashboardRules.DeadlineRange(today);

        from.ShouldBe(today);
        toExclusive.ShouldBe(today.AddDays(61));
    }

    [Fact]
    public async Task A_section_that_builds_is_ok_with_its_data()
    {
        var section = await DashboardRules.RunAsync("kegs", () => Task.FromResult("data"), NullLogger.Instance);

        section.State.ShouldBe("ok");
        section.Data.ShouldBe("data");
        section.Error.ShouldBeNull();
    }

    [Fact]
    public async Task A_section_that_throws_is_unavailable_with_a_plain_message_and_no_details()
    {
        var section = await DashboardRules.RunAsync<string>("tap board", () => throw new InvalidOperationException("secret connection string"), NullLogger.Instance);

        section.State.ShouldBe("unavailable");
        section.Data.ShouldBeNull();
        section.Error.ShouldBe("The tap board could not be read just now.");
        section.Error!.ShouldNotContain("secret");
    }

    [Fact]
    public async Task A_failure_in_one_section_leaves_the_others_untouched()
    {
        var failed = await DashboardRules.RunAsync<string>("calendar", () => throw new InvalidOperationException(), NullLogger.Instance);
        var fine = await DashboardRules.RunAsync("batches", () => Task.FromResult("b"), NullLogger.Instance);

        failed.State.ShouldBe("unavailable");
        fine.State.ShouldBe("ok");
    }

    [Fact]
    public async Task Cancellation_is_not_swallowed()
    {
        await Should.ThrowAsync<OperationCanceledException>(async () =>
            await DashboardRules.RunAsync<string>("kegs", () => throw new OperationCanceledException(), NullLogger.Instance));
    }

    // ---- Kegs: empty soon -----------------------------------------------------------------------------------------

    private static FillSpan Span(int lastOffsetWeeks, bool open = false) =>
        new(Guid.NewGuid(), Monday.AddDays(-28), open ? null : Monday.AddDays(7 * lastOffsetWeeks), DateTimeOffset.UnixEpoch);

    [Fact]
    public void Empty_soon_takes_fills_ending_this_week_or_within_two_weeks()
    {
        var thisWeek = Span(0);
        var inTwo = Span(2);
        var inThree = Span(3);

        KegRules.EmptySoon([thisWeek, inTwo, inThree], Monday, 2).ShouldBe([thisWeek.Id, inTwo.Id]);
    }

    [Fact]
    public void Empty_soon_keeps_a_fill_whose_week_has_passed_but_is_not_emptied()
    {
        var late = Span(-1);

        KegRules.EmptySoon([late], Monday, 2).ShouldBe([late.Id]);
    }

    [Fact]
    public void Empty_soon_leaves_out_open_ended_fills()
    {
        KegRules.EmptySoon([Span(0, open: true)], Monday, 2).ShouldBeEmpty();
    }
}
