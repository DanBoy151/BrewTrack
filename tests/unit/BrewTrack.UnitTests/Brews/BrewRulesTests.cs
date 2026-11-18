using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using Shouldly;

namespace BrewTrack.UnitTests.Brews;

public class BrewRulesTests
{
    private static readonly Guid Bucket = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid Conical = Guid.Parse("00000000-0000-0000-0000-0000000000c1");

    private static DateOnly D(string s) => DateOnly.Parse(s);

    private static Slot S(Guid fermenter, string start, int weeks) => new(fermenter, D(start), weeks);

    // ---- Overlap detection (Data Model 4.3) ----------------------------------------------------------------

    [Fact]
    public void Slots_in_different_fermenters_never_overlap()
    {
        S(Bucket, "2026-11-23", 3).Overlaps(S(Conical, "2026-11-23", 3)).ShouldBeFalse();
    }

    [Fact]
    public void Slots_that_share_a_week_overlap()
    {
        S(Bucket, "2026-11-23", 3).Overlaps(S(Bucket, "2026-12-07", 3)).ShouldBeTrue();   // share the week of 7 Dec
    }

    [Fact]
    public void A_slot_fully_inside_another_overlaps()
    {
        S(Bucket, "2026-11-23", 6).Overlaps(S(Bucket, "2026-12-07", 1)).ShouldBeTrue();
        S(Bucket, "2026-12-07", 1).Overlaps(S(Bucket, "2026-11-23", 6)).ShouldBeTrue();
    }

    [Fact]
    public void Adjacent_slots_do_not_overlap()
    {
        // The first ends (exclusive) on Monday 14 Dec, which is when the second starts.
        S(Bucket, "2026-11-23", 3).Overlaps(S(Bucket, "2026-12-14", 2)).ShouldBeFalse();
        S(Bucket, "2026-12-14", 2).Overlaps(S(Bucket, "2026-11-23", 3)).ShouldBeFalse();
    }

    [Fact]
    public void The_end_week_is_exclusive_and_crosses_the_year_boundary()
    {
        // 2026-12-28 is ISO week 53 of 2026. Two weeks later is Monday 2027-01-11.
        S(Bucket, "2026-12-28", 2).EndWeek.ShouldBe(D("2027-01-11"));
    }

    [Fact]
    public void Find_overlaps_excludes_the_brew_itself_and_other_fermenters()
    {
        var self = Guid.NewGuid();
        var clash = Guid.NewGuid();
        var elsewhere = Guid.NewGuid();
        var later = Guid.NewGuid();
        var others = new (Guid, Slot)[]
        {
            (self, S(Bucket, "2026-11-23", 3)),
            (clash, S(Bucket, "2026-12-07", 2)),
            (elsewhere, S(Conical, "2026-11-23", 3)),
            (later, S(Bucket, "2027-02-01", 2)),
        };

        BrewRules.FindOverlaps(S(Bucket, "2026-11-23", 3), self, others).ShouldBe([clash]);
    }

    [Fact]
    public void Find_overlaps_returns_nothing_for_a_free_slot()
    {
        BrewRules.FindOverlaps(S(Bucket, "2026-11-23", 3), null, []).ShouldBeEmpty();
    }

    // ---- Overlap groups for the calendar read model ---------------------------------------------------------

    [Fact]
    public void Two_overlapping_brews_form_one_group_covering_the_shared_weeks()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();

        var groups = BrewRules.OverlapGroups([(a, S(Bucket, "2026-11-23", 3)), (b, S(Bucket, "2026-12-07", 3))]);

        var group = groups.ShouldHaveSingleItem();
        group.FermenterId.ShouldBe(Bucket);
        group.BrewIds.ShouldBe([a, b], ignoreOrder: true);
        group.FromWeek.ShouldBe(D("2026-12-07"));
        group.ToWeek.ShouldBe(D("2026-12-07"));
    }

    [Fact]
    public void Adjacent_brews_form_no_group()
    {
        BrewRules.OverlapGroups([(Guid.NewGuid(), S(Bucket, "2026-11-23", 3)), (Guid.NewGuid(), S(Bucket, "2026-12-14", 3))])
            .ShouldBeEmpty();
    }

    [Fact]
    public void Brews_in_different_fermenters_form_no_group()
    {
        BrewRules.OverlapGroups([(Guid.NewGuid(), S(Bucket, "2026-11-23", 3)), (Guid.NewGuid(), S(Conical, "2026-11-23", 3))])
            .ShouldBeEmpty();
    }

    [Fact]
    public void A_chain_of_overlaps_is_one_group_and_a_separate_pair_is_another()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid(); var c = Guid.NewGuid();
        var d = Guid.NewGuid(); var e = Guid.NewGuid();

        var groups = BrewRules.OverlapGroups(
        [
            (a, S(Bucket, "2026-11-02", 3)),    // 2 Nov - 23 Nov
            (b, S(Bucket, "2026-11-16", 3)),    // overlaps a (week of 16 Nov) and c
            (c, S(Bucket, "2026-11-30", 2)),    // overlaps b (week of 30 Nov)
            (d, S(Bucket, "2027-02-01", 2)),
            (e, S(Bucket, "2027-02-08", 2)),    // overlaps d (week of 8 Feb)
        ]);

        groups.Count.ShouldBe(2);
        groups[0].BrewIds.ShouldBe([a, b, c], ignoreOrder: true);
        groups[0].FromWeek.ShouldBe(D("2026-11-16"));
        groups[0].ToWeek.ShouldBe(D("2026-11-30"));
        groups[1].BrewIds.ShouldBe([d, e], ignoreOrder: true);
        groups[1].FromWeek.ShouldBe(D("2027-02-08"));
    }

    // ---- Duplicate: next free weeks -------------------------------------------------------------------------

    [Fact]
    public void Duplicate_starts_at_the_end_of_the_original_when_that_is_free()
    {
        var original = S(Bucket, "2026-11-23", 3);

        BrewRules.NextFreeStart(original, [original]).ShouldBe(D("2026-12-14"));
    }

    [Fact]
    public void Duplicate_skips_past_brews_that_are_in_the_way()
    {
        var original = S(Bucket, "2026-11-23", 3);
        var others = new[] { original, S(Bucket, "2026-12-14", 1), S(Bucket, "2026-12-28", 2) };

        // 14 Dec is taken, 21 Dec would run into 28 Dec (3 weeks long), 11 Jan is free after the brew ending 11 Jan.
        BrewRules.NextFreeStart(original, others).ShouldBe(D("2027-01-11"));
    }

    [Fact]
    public void Duplicate_uses_a_gap_that_is_exactly_long_enough()
    {
        var original = S(Bucket, "2026-11-23", 2);
        var others = new[] { original, S(Bucket, "2026-12-07", 1), S(Bucket, "2026-12-28", 1) };

        // 14 Dec - 28 Dec is two free weeks: exactly the length needed.
        BrewRules.NextFreeStart(original, others).ShouldBe(D("2026-12-14"));
    }

    [Fact]
    public void Duplicate_ignores_brews_in_other_fermenters()
    {
        var original = S(Bucket, "2026-11-23", 3);

        BrewRules.NextFreeStart(original, [original, S(Conical, "2026-12-14", 10)]).ShouldBe(D("2026-12-14"));
    }

    // ---- Slot validation ------------------------------------------------------------------------------------

    [Fact]
    public void A_complete_slot_on_a_monday_is_valid()
    {
        BrewRules.CheckSlot(Bucket, D("2026-11-23"), 3).ShouldBeEmpty();
    }

    [Fact]
    public void No_slot_at_all_is_valid()
    {
        BrewRules.CheckSlot(null, null, null).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void A_partly_filled_slot_is_rejected_with_slot_incomplete(bool fermenter, bool start, bool duration)
    {
        var ex = Should.Throw<AppException>(() => BrewRules.CheckSlot(
            fermenter ? Bucket : null, start ? D("2026-11-23") : null, duration ? 3 : null));

        ex.Code.ShouldBe("SLOT_INCOMPLETE");
        ex.Status.ShouldBe(400);
    }

    [Theory]
    [InlineData("2026-11-24")]   // Tuesday
    [InlineData("2026-11-22")]   // Sunday
    [InlineData("2027-01-01")]   // a Friday, ISO week 53 of 2026
    public void A_start_week_that_is_not_a_monday_is_rejected(string date)
    {
        var ex = Should.Throw<AppException>(() => BrewRules.CheckSlot(Bucket, D(date), 3));

        ex.Code.ShouldBe("NOT_A_MONDAY");
        ex.Status.ShouldBe(400);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(521)]
    public void A_duration_outside_one_to_the_maximum_is_a_field_error(int weeks)
    {
        BrewRules.CheckSlot(Bucket, D("2026-11-23"), weeks).ShouldContainKey("durationWeeks");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(520)]
    public void The_duration_limits_themselves_are_allowed(int weeks)
    {
        BrewRules.CheckSlot(Bucket, D("2026-11-23"), weeks).ShouldBeEmpty();
    }

    // ---- Labels, colours, "done" ----------------------------------------------------------------------------

    [Fact]
    public void Week_labels_follow_the_shared_iso_week_rules()
    {
        BrewRules.WeekLabel(D("2026-12-28")).ShouldBe("W53");
        BrewRules.WeekLabel(D("2027-01-04")).ShouldBe("W01");
        BrewRules.SpanLabel(D("2026-12-14"), 3).ShouldBe("W51–W53");
        BrewRules.SpanLabel(D("2026-12-28"), 2).ShouldBe("W53–W01");
        BrewRules.SpanLabel(D("2026-11-23"), 1).ShouldBe("W48");
    }

    [Fact]
    public void The_palette_has_twelve_distinct_valid_colours()
    {
        BrewRules.Palette.Count.ShouldBe(12);
        BrewRules.Palette.Distinct(StringComparer.OrdinalIgnoreCase).Count().ShouldBe(12);
        BrewRules.Palette.ShouldAllBe(c => BrewRules.IsColour(c));
    }

    [Theory]
    [InlineData("#3A86FF", true)]
    [InlineData("#3a86ff", true)]
    [InlineData("3A86FF", false)]
    [InlineData("#3A86F", false)]
    [InlineData("#3A86FG", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Colours_must_be_a_hash_and_six_hex_digits(string? value, bool valid)
    {
        BrewRules.IsColour(value).ShouldBe(valid);
    }

    [Fact]
    public void The_first_brew_gets_the_first_palette_colour()
    {
        BrewRules.NextColour([]).ShouldBe(BrewRules.Palette[0]);
    }

    [Fact]
    public void New_brews_take_the_palette_in_turn_and_then_start_again()
    {
        var used = new List<string>();
        for (var i = 0; i < 12; i++) used.Add(BrewRules.NextColour(used));
        used.ShouldBe(BrewRules.Palette);

        BrewRules.NextColour(used).ShouldBe(BrewRules.Palette[0]);
    }

    [Fact]
    public void The_least_used_colour_is_chosen_and_colours_outside_the_palette_are_ignored()
    {
        var inUse = BrewRules.Palette.Skip(1).Append("#123456");   // everything except the first is used once

        BrewRules.NextColour(inUse).ShouldBe(BrewRules.Palette[0]);
    }

    [Theory]
    [InlineData("2026-11-23", 3, "2026-12-14", true)]    // ended exactly this week
    [InlineData("2026-11-23", 3, "2026-12-07", false)]   // still running in its last week
    [InlineData("2026-11-23", 3, "2027-02-01", true)]
    public void A_brew_is_done_once_its_end_week_has_been_reached(string start, int weeks, string today, bool done)
    {
        var row = new BrewRow { Name = "x", Colour = "#E9A23B", FermenterId = Bucket, StartWeek = D(start), DurationWeeks = weeks };

        BrewDto.From(row, D(today)).IsDone.ShouldBe(done);
    }

    [Fact]
    public void A_brew_with_no_slot_is_never_done_and_has_no_end_week()
    {
        var dto = BrewDto.From(new BrewRow { Name = "x", Colour = "#E9A23B" }, D("2030-01-07"));

        dto.IsDone.ShouldBeFalse();
        dto.EndWeek.ShouldBeNull();
    }

    [Fact]
    public void Package_by_is_the_end_of_the_block()
    {
        var row = new BrewRow { Name = "x", Colour = "#E9A23B", FermenterId = Bucket, StartWeek = D("2026-11-23"), DurationWeeks = 4 };

        BrewDto.From(row, D("2026-11-23")).EndWeek.ShouldBe(D("2026-12-21"));
    }

    [Theory]
    [InlineData("2026-11-23T10:00:00Z", "UTC", "2026-11-23")]
    [InlineData("2026-11-29T23:30:00Z", "UTC", "2026-11-23")]        // Sunday night UTC
    [InlineData("2026-11-29T23:30:00Z", "Pacific/Auckland", "2026-11-30")]   // already Monday there
    [InlineData("2027-01-01T12:00:00Z", "UTC", "2026-12-28")]        // ISO week 53 of 2026
    public void The_current_week_is_read_in_the_configured_time_zone(string now, string zone, string monday)
    {
        LocalWeek.CurrentMonday(DateTimeOffset.Parse(now), zone).ShouldBe(D(monday));
    }

    [Fact]
    public void An_unknown_time_zone_falls_back_to_utc()
    {
        LocalWeek.CurrentMonday(DateTimeOffset.Parse("2026-11-25T10:00:00Z"), "Not/AZone").ShouldBe(D("2026-11-23"));
    }
}
