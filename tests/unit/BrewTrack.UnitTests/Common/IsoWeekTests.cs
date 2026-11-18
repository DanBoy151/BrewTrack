using BrewTrack.Api.Common;
using BrewTrack.TestSupport;
using Shouldly;

namespace BrewTrack.UnitTests.Common;

public class IsoWeekTests
{
    private static readonly DateVectors Vectors = DateVectors.Load();

    public static TheoryData<string> DateCases() => new(Vectors.Dates.Select(v => v.Date));

    [Theory]
    [MemberData(nameof(DateCases))]
    public void Of_returns_the_iso_year_and_week(string date)
    {
        var v = Vectors.Dates.Single(x => x.Date == date);
        var (year, week) = IsoWeek.Of(DateOnly.Parse(v.Date));
        year.ShouldBe(v.IsoYear);
        week.ShouldBe(v.IsoWeek);
    }

    [Theory]
    [MemberData(nameof(DateCases))]
    public void Label_and_monday_match_the_shared_vectors(string date)
    {
        var v = Vectors.Dates.Single(x => x.Date == date);
        var d = DateOnly.Parse(v.Date);
        IsoWeek.Label(d).ShouldBe(v.Label);
        IsoWeek.MondayOf(d).ShouldBe(DateOnly.Parse(v.Monday));
        IsoWeek.IsMonday(d).ShouldBe(v.IsMonday);
    }

    [Fact]
    public void Weeks_in_year_matches_the_vectors()
    {
        foreach (var v in Vectors.WeeksInYear) IsoWeek.WeeksInYear(v.IsoYear).ShouldBe(v.Weeks, $"year {v.IsoYear}");
    }

    [Fact]
    public void Add_weeks_matches_the_vectors()
    {
        foreach (var v in Vectors.AddWeeks)
            IsoWeek.AddWeeks(DateOnly.Parse(v.From), v.Weeks).ShouldBe(DateOnly.Parse(v.Result));
    }

    [Fact]
    public void Monday_of_iso_week_matches_the_vectors()
    {
        foreach (var v in Vectors.FromIso)
            IsoWeek.MondayOfIsoWeek(v.IsoYear, v.IsoWeek).ShouldBe(DateOnly.Parse(v.Monday));
    }

    [Fact]
    public void The_week_that_holds_new_year_belongs_to_the_old_year_in_2026()
    {
        // The case the whole calendar logic has to get right: 2027-01-01 is still in week 53 of 2026.
        IsoWeek.Label(new DateOnly(2027, 1, 1)).ShouldBe("2026-W53");
        IsoWeek.Label(new DateOnly(2027, 1, 4)).ShouldBe("2027-W01");
    }

    [Fact]
    public void Every_day_of_a_week_has_the_same_monday_and_label()
    {
        var monday = new DateOnly(2026, 12, 28);
        for (var i = 0; i < 7; i++)
        {
            var d = monday.AddDays(i);
            IsoWeek.MondayOf(d).ShouldBe(monday);
            IsoWeek.Label(d).ShouldBe("2026-W53");
        }
    }
}
