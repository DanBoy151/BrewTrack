using System.Text.Json.Nodes;
using BrewTrack.Api.Competitions;
using BrewTrack.Api.Platform.Export;
using Shouldly;

namespace BrewTrack.UnitTests.Competitions;

public class CompetitionRulesTests
{
    private static DateOnly D(string s) => DateOnly.Parse(s);

    [Fact]
    public void The_default_chain_counts_three_weeks_back_from_shipping_twice()
    {
        var chain = CompetitionRules.ResolveChain(D("2026-12-18"), null, false, null, false, 3, 3);

        chain.ConditionBy.ShouldBe(D("2026-11-27"));
        chain.BrewBy.ShouldBe(D("2026-11-06"));
        chain.ConditionByIsManual.ShouldBeFalse();
    }

    [Fact]
    public void Custom_lead_weeks_are_used()
    {
        var chain = CompetitionRules.ResolveChain(D("2026-12-18"), null, false, null, false, 2, 5);

        chain.ConditionBy.ShouldBe(D("2026-12-04"));
        chain.BrewBy.ShouldBe(D("2026-10-30"));
    }

    [Fact]
    public void The_chain_crosses_the_year_end()
    {
        var chain = CompetitionRules.ResolveChain(D("2027-01-08"), null, false, null, false, 3, 3);

        chain.ConditionBy.ShouldBe(D("2026-12-18"));
        chain.BrewBy.ShouldBe(D("2026-11-27"));
    }

    [Fact]
    public void A_changed_shipping_date_moves_calculated_dates_but_not_manual_ones()
    {
        var moved = CompetitionRules.ResolveChain(D("2027-01-01"), D("2026-12-01"), true, D("2026-10-01"), false, 3, 3);

        moved.ConditionBy.ShouldBe(D("2026-12-01"));        // typed, stays
        moved.ConditionByIsManual.ShouldBeTrue();
        moved.ProposedConditionBy.ShouldBe(D("2026-12-11")); // what the app would propose
        moved.BrewBy.ShouldBe(D("2026-11-10"));              // calculated, follows the condition-by that applies
    }

    [Fact]
    public void A_manual_brew_by_is_never_recalculated()
    {
        var chain = CompetitionRules.ResolveChain(D("2027-01-01"), null, false, D("2026-10-05"), true, 3, 3);

        chain.BrewBy.ShouldBe(D("2026-10-05"));
        chain.ProposedBrewBy.ShouldBe(D("2026-11-20"));
    }

    [Fact]
    public void Without_a_shipping_date_nothing_is_calculated()
    {
        var chain = CompetitionRules.ResolveChain(null, null, false, null, false, 3, 3);

        chain.ConditionBy.ShouldBeNull();
        chain.BrewBy.ShouldBeNull();
    }

    [Fact]
    public void The_season_is_the_year_it_is_judged_then_shipped_then_entered_then_added()
    {
        var created = new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero);
        CompetitionRules.SeasonYear(new CompetitionRow { JudgingDate = D("2027-02-01"), ShippingDeadline = D("2026-12-20"), CreatedAt = created }).ShouldBe(2027);
        CompetitionRules.SeasonYear(new CompetitionRow { ShippingDeadline = D("2026-12-20"), EntryDeadline = D("2026-11-01"), CreatedAt = created }).ShouldBe(2026);
        CompetitionRules.SeasonYear(new CompetitionRow { EntryDeadline = D("2026-11-01"), CreatedAt = created }).ShouldBe(2026);
        CompetitionRules.SeasonYear(new CompetitionRow { CreatedAt = created }).ShouldBe(2025);
    }

    [Fact]
    public void Points_follow_the_setting_and_unplaced_entries_score_nothing()
    {
        var medals = new string?[] { Medals.Gold, Medals.Gold, Medals.Silver, Medals.Bronze, null };

        CompetitionRules.Points(medals, BotyPoints.Default).ShouldBe(3 + 3 + 2 + 1);
        CompetitionRules.Points(medals, new BotyPoints(5, 3, 1)).ShouldBe(5 + 5 + 3 + 1);
        CompetitionRules.Count(medals).ShouldBe((2, 1, 1));
    }

    [Theory]
    [InlineData("2026-11-19", "2026-11-26", 7, true)]    // exactly the lead time
    [InlineData("2026-11-19", "2026-11-27", 7, false)]   // one day too early
    [InlineData("2026-11-19", "2026-11-19", 7, true)]    // today
    [InlineData("2026-11-19", "2026-11-18", 7, false)]   // passed: never created afterwards (V23)
    public void A_notification_exists_only_within_the_lead_window(string today, string due, int lead, bool expected) =>
        CompetitionRules.IsInLeadWindow(D(due), D(today), lead).ShouldBe(expected);

    [Fact]
    public void A_pop_up_is_due_only_when_unshown_and_not_passed()
    {
        var shown = DateTimeOffset.UtcNow;
        CompetitionRules.IsPopupDue(null, D("2026-11-25"), D("2026-11-19")).ShouldBeTrue();
        CompetitionRules.IsPopupDue(shown, D("2026-11-25"), D("2026-11-19")).ShouldBeFalse();
        CompetitionRules.IsPopupDue(null, D("2026-11-18"), D("2026-11-19")).ShouldBeFalse();   // stays listed, no pop-up (V23)
    }

    [Fact]
    public void An_export_from_version_1_gains_empty_tables_for_stage_4()
    {
        var document = new JsonObject { ["format_version"] = 1, ["data"] = new JsonObject { ["keg"] = new JsonArray() } };

        var from = ImportUpgrades.Apply(document, [new V1ToV2Upgrader()], 2);

        from.ShouldBe(1);
        document["format_version"]!.GetValue<int>().ShouldBe(2);
        foreach (var table in V1ToV2Upgrader.NewTables) document["data"]![table]!.AsArray().Count.ShouldBe(0);
    }

    [Theory]
    [InlineData("https://drive.google.com/file/d/abc/view", true)]
    [InlineData("http://example.org/x.pdf", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("ftp://example.org/x", false)]
    [InlineData("not a url", false)]
    public void Only_web_addresses_are_accepted_as_links(string url, bool ok) =>
        CompetitionValidation.IsWebAddress(url).ShouldBe(ok);
}
