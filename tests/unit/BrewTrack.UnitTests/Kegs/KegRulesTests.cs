using BrewTrack.Api.Kegs;
using Shouldly;

namespace BrewTrack.UnitTests.Kegs;

public class KegRulesTests
{
    private static readonly DateOnly W46 = new(2026, 11, 9);
    private static DateOnly Week(int offset) => W46.AddDays(7 * offset);
    private static readonly IReadOnlyList<DateOnly> EightWeeks = Enumerable.Range(0, 8).Select(Week).ToList();
    private static readonly DateTimeOffset Created = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);

    private static FillSpan Span(int filled, int? last, int ageDays = 0) =>
        new(Guid.NewGuid(), Week(filled), last is { } l ? Week(l) : null, Created.AddDays(ageDays));

    private static CellState[] States(params FillSpan[] fills) => KegRules.Cells(fills, EightWeeks).Select(c => c.State).ToArray();

    // ---- Where a fill ends ------------------------------------------------------------------------------------

    [Fact]
    public void The_emptied_week_beats_the_scale_estimate_which_beats_the_manual_week()
    {
        KegRules.LastWeek(Week(0), Week(2), new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero), Week(5)).ShouldBe(Week(2));
        KegRules.LastWeek(Week(0), null, new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero), Week(5)).ShouldBe(Week(2));   // Wednesday of week 48 is in the week of 23 Nov
        KegRules.LastWeek(Week(0), null, null, Week(5)).ShouldBe(Week(5));
    }

    [Fact]
    public void A_fill_with_no_end_is_open_ended()
    {
        KegRules.LastWeek(Week(0), null, null, null).ShouldBeNull();
    }

    [Fact]
    public void An_end_before_the_fill_week_is_held_at_the_fill_week()
    {
        KegRules.LastWeek(Week(3), null, null, Week(1)).ShouldBe(Week(3));
    }

    // ---- Grid cells -------------------------------------------------------------------------------------------

    [Fact]
    public void A_keg_with_no_fills_is_empty_in_every_week()
    {
        States().ShouldAllBe(s => s == CellState.Empty);
    }

    [Fact]
    public void The_week_of_filling_is_newly_filled_and_the_weeks_after_are_occupied()
    {
        States(Span(2, 4)).ShouldBe([
            CellState.Empty, CellState.Empty, CellState.NewlyFilled, CellState.Occupied, CellState.Occupied,
            CellState.Empty, CellState.Empty, CellState.Empty]);
    }

    [Fact]
    public void An_open_ended_fill_stays_occupied_to_the_end_of_the_grid()
    {
        States(Span(5, null)).Skip(5).ShouldBe([CellState.NewlyFilled, CellState.Occupied, CellState.Occupied]);
    }

    [Fact]
    public void A_fill_from_before_the_window_is_occupied_from_the_first_week_and_never_newly_filled()
    {
        States(Span(-3, 1)).Take(3).ShouldBe([CellState.Occupied, CellState.Occupied, CellState.Empty]);
    }

    [Fact]
    public void A_fill_planned_for_after_the_window_does_not_show()
    {
        States(Span(9, null)).ShouldAllBe(s => s == CellState.Empty);
    }

    [Fact]
    public void The_last_week_is_still_occupied_and_the_next_is_empty()
    {
        var cells = KegRules.Cells([Span(0, 3)], EightWeeks);
        cells[3].State.ShouldBe(CellState.Occupied);
        cells[4].State.ShouldBe(CellState.Empty);
    }

    [Fact]
    public void Overlapping_fills_show_the_latest_and_mark_the_shared_weeks()
    {
        var first = Span(0, 4);
        var second = Span(3, 6);
        var cells = KegRules.Cells([first, second], EightWeeks);

        cells.Select(c => c.Overlap).ShouldBe([false, false, false, true, true, false, false, false]);
        cells[2].FillId.ShouldBe(first.Id);
        cells[3].FillId.ShouldBe(second.Id);
        cells[3].State.ShouldBe(CellState.NewlyFilled);
        cells[4].FillId.ShouldBe(second.Id);
    }

    [Fact]
    public void Back_to_back_fills_do_not_overlap()
    {
        var cells = KegRules.Cells([Span(0, 2), Span(3, 5)], EightWeeks);
        cells.ShouldAllBe(c => !c.Overlap);
        cells[3].State.ShouldBe(CellState.NewlyFilled);
    }

    [Fact]
    public void The_grid_follows_the_weeks_it_is_given_across_an_iso_year_boundary()
    {
        var weeks = new[] { new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 28), new DateOnly(2027, 1, 4) };
        var fill = new FillSpan(Guid.NewGuid(), new DateOnly(2026, 12, 28), new DateOnly(2027, 1, 4), Created);
        KegRules.Cells([fill], weeks).Select(c => c.State).ShouldBe([CellState.Empty, CellState.NewlyFilled, CellState.Occupied]);
    }

    // ---- Overlap between fills --------------------------------------------------------------------------------

    [Theory]
    [InlineData(0, 3, 3, 5, true)]    // share week 3
    [InlineData(0, 3, 4, 6, false)]   // adjacent
    [InlineData(0, 5, 2, 3, true)]    // one inside the other
    [InlineData(0, 2, 5, 7, false)]
    public void Fills_overlap_when_they_share_a_week(int aStart, int aEnd, int bStart, int bEnd, bool expected)
    {
        Span(aStart, aEnd).Overlaps(Span(bStart, bEnd)).ShouldBe(expected);
        Span(bStart, bEnd).Overlaps(Span(aStart, aEnd)).ShouldBe(expected);
    }

    [Fact]
    public void An_open_ended_fill_overlaps_everything_that_starts_after_it()
    {
        Span(0, null).Overlaps(Span(20, 22)).ShouldBeTrue();
        Span(5, null).Overlaps(Span(0, 4)).ShouldBeFalse();
    }

    [Fact]
    public void Overlap_search_leaves_out_the_fill_itself()
    {
        var mine = Span(0, 3);
        var other = Span(2, 4);
        KegRules.OverlappingFills(mine, [mine, other, Span(6, 7)]).ShouldBe([other.Id]);
    }

    // ---- Loans ------------------------------------------------------------------------------------------------

    [Fact]
    public void A_loan_is_overdue_only_while_out_and_after_the_expected_date()
    {
        var today = new DateOnly(2026, 11, 18);
        KegRules.IsOverdue(new DateOnly(2026, 11, 17), null, today).ShouldBeTrue();
        KegRules.IsOverdue(new DateOnly(2026, 11, 18), null, today).ShouldBeFalse();   // due today is not late yet
        KegRules.IsOverdue(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 20), today).ShouldBeFalse();   // returned
        KegRules.DaysOverdue(new DateOnly(2026, 11, 13), null, today).ShouldBe(5);
        KegRules.DaysOverdue(new DateOnly(2026, 11, 25), null, today).ShouldBe(0);
    }

    // ---- Volumes and status -----------------------------------------------------------------------------------

    [Theory]
    [InlineData(19, 19, false)]
    [InlineData(19.01, 19, true)]
    [InlineData(5, 19, false)]
    public void A_fill_is_too_big_only_when_it_is_more_than_the_keg_holds(double fill, double keg, bool exceeds)
    {
        KegRules.ExceedsKeg((decimal)fill, (decimal)keg).ShouldBe(exceeds);
    }

    [Fact]
    public void Emptied_uses_the_requested_week_or_this_week_but_never_before_the_fill()
    {
        var thisWeek = Week(4);
        KegRules.ResolveEmptied("emptied", Week(2), Week(0), thisWeek).ShouldBe(("emptied", Week(2)));
        KegRules.ResolveEmptied("emptied", null, Week(0), thisWeek).ShouldBe(("emptied", thisWeek));
        KegRules.ResolveEmptied("emptied", null, Week(6), thisWeek).ShouldBe(("emptied", Week(6)));
    }

    [Theory]
    [InlineData("planned")]
    [InlineData("filled")]
    public void Any_other_status_clears_the_emptied_week_so_status_can_move_in_any_direction(string status)
    {
        KegRules.ResolveEmptied(status, Week(2), Week(0), Week(4)).ShouldBe((status, null));
    }

    [Fact]
    public void The_fill_row_gives_its_span_from_its_dates()
    {
        var row = new KegFillRow
        {
            Id = Guid.NewGuid(), FilledWeek = Week(1), ExpectedEmptyWeek = Week(4), CreatedAt = Created, Status = "filled",
        };
        KegRules.SpanOf(row).LastWeek.ShouldBe(Week(4));
        row.EmptiedWeek = Week(3);
        KegRules.SpanOf(row).LastWeek.ShouldBe(Week(3));
    }
}
