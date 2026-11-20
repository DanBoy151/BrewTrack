using System.Net;
using System.Text.Json;
using BrewTrack.IntegrationTests.Infrastructure;
using BrewTrack.TestSupport;
using Shouldly;

namespace BrewTrack.IntegrationTests;

/// <summary>
/// The home screen endpoint (Implementation Plan, stage 6) against a real database and the Brewfather stand-in. The clock is fixed at
/// Wednesday 2026-11-18, so this week is the one starting Monday 2026-11-16. Most tests check that the dashboard says exactly what
/// the owning module says for the same data.
/// </summary>
[Collection(PostgresCollection.Name)]
public class DashboardApiTests(PostgresFixture postgres) : KegApiTestBase(postgres)
{
    private const string FermentingId = "id-0050";

    private BrewfatherStub Stub => Factory.Stub;

    private async Task SyncAsync() =>
        (await PostAsync("/api/integrations/brewfather/refresh?wait=true")).Status.ShouldBe(HttpStatusCode.OK);

    private Task<JsonElement> DashboardAsync() => GetJsonAsync("/api/dashboard");

    private static JsonElement Data(JsonElement dashboard, string section)
    {
        var s = dashboard.GetProperty(section);
        Str(s, "state").ShouldBe("ok", s.GetRawText());
        return s.GetProperty("data");
    }

    private static string Canon(JsonElement element) => element.GetRawText();

    [Fact]
    public async Task An_empty_brewery_returns_every_section_ok_and_empty()
    {
        var dashboard = await DashboardAsync();

        Str(dashboard, "today").ShouldBe("2026-11-18");
        Str(dashboard, "currentMonday").ShouldBe("2026-11-16");
        foreach (var name in new[] { "providers", "calendar", "taps", "kegs", "competitions", "batches" })
            Str(dashboard.GetProperty(name), "state").ShouldBe("ok", name);
        Data(dashboard, "kegs").GetProperty("emptySoon").GetArrayLength().ShouldBe(0);
        Data(dashboard, "kegs").GetProperty("loans").GetArrayLength().ShouldBe(0);
        Data(dashboard, "batches").GetProperty("batches").GetArrayLength().ShouldBe(0);
        Data(dashboard, "competitions").GetProperty("deadlines").GetArrayLength().ShouldBe(0);
        Data(dashboard, "competitions").GetProperty("boty").GetProperty("totalPoints").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task The_calendar_section_is_the_calendar_endpoint_for_this_week_and_the_next_four()
    {
        var fermenter = await CreateFermenterAsync();
        await CreateBrewAsync("Pale", fermenter.Id, "2026-11-16", 3);
        await CreateBrewAsync("Too far", fermenter.Id, "2027-02-01", 1);

        var dashboard = await DashboardAsync();

        var calendar = Data(dashboard, "calendar");
        calendar.GetProperty("weeks").GetArrayLength().ShouldBe(5);
        Str(calendar, "from").ShouldBe("2026-11-16");
        Str(calendar, "to").ShouldBe("2026-12-14");
        Canon(calendar).ShouldBe(Canon(await CalendarAsync("2026-11-16", "2026-12-14")));
        calendar.GetProperty("brews").EnumerateArray().Select(b => Str(b, "name")).ShouldBe(["Pale"]);
    }

    [Fact]
    public async Task The_tap_board_section_is_the_tap_board_endpoint()
    {
        var keg = await CreateKegAsync("Keg 01");
        var fill = await CreateFillAsync(keg.Id, "House Pale", status: "filled");
        var (_, tap) = await OneTapAsync();
        (await AssignAsync(tap.Id, fill.Id)).Status.ShouldBe(HttpStatusCode.OK);

        var dashboard = await DashboardAsync();

        Canon(Data(dashboard, "taps")).ShouldBe(Canon(await BoardAsync()));
    }

    [Fact]
    public async Task Kegs_empty_soon_lists_filled_kegs_due_within_two_weeks_and_late_ones_but_not_far_or_open_ended_ones()
    {
        var soon = await CreateKegAsync("Keg Soon");
        var late = await CreateKegAsync("Keg Late");
        var far = await CreateKegAsync("Keg Far");
        var open = await CreateKegAsync("Keg Open");
        var planned = await CreateKegAsync("Keg Planned");
        await CreateFillAsync(soon.Id, "Soon", filledWeek: "2026-11-02", expectedEmptyWeek: "2026-11-30", status: "filled");
        await CreateFillAsync(late.Id, "Late", filledWeek: "2026-10-12", expectedEmptyWeek: "2026-11-09", status: "filled");
        await CreateFillAsync(far.Id, "Far", filledWeek: "2026-11-02", expectedEmptyWeek: "2026-12-28", status: "filled");
        await CreateFillAsync(open.Id, "Open", filledWeek: "2026-11-02", status: "filled");
        await CreateFillAsync(planned.Id, "Planned", filledWeek: "2026-11-16", expectedEmptyWeek: "2026-11-23", status: "planned");

        var kegs = Data(await DashboardAsync(), "kegs");

        var rows = kegs.GetProperty("emptySoon").EnumerateArray().ToList();
        rows.Select(r => Str(r, "kegName")).ShouldBe(["Keg Late", "Keg Soon"]);
        rows[0].GetProperty("late").GetBoolean().ShouldBeTrue();
        rows[1].GetProperty("late").GetBoolean().ShouldBeFalse();
        Str(rows[1], "lastWeek").ShouldBe("2026-11-30");
        Str(rows[1].GetProperty("fill"), "beer").ShouldBe("Soon");
    }

    [Fact]
    public async Task An_emptied_fill_is_not_empty_soon()
    {
        var keg = await CreateKegAsync();
        var fill = await CreateFillAsync(keg.Id, filledWeek: "2026-11-02", expectedEmptyWeek: "2026-11-23", status: "filled");
        (await PostAsync($"/api/keg-fills/{fill.Id}/empty", new { emptiedWeek = "2026-11-16", version = fill.Version })).Status.ShouldBe(HttpStatusCode.OK);

        Data(await DashboardAsync(), "kegs").GetProperty("emptySoon").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task The_loans_are_the_open_loans_with_the_overdue_flag_the_keg_module_gives()
    {
        var a = await CreateKegAsync("Keg A");
        var b = await CreateKegAsync("Keg B");
        var c = await CreateKegAsync("Keg C");
        await LoanAsync(a.Id, "Late", "2026-10-01", "2026-11-10");
        await LoanAsync(b.Id, "Fine", "2026-11-10", "2026-12-20");
        var returned = await LoanAsync(c.Id, "Back", "2026-10-01", "2026-11-01");
        await PostAsync($"/api/keg-loans/{returned.Id}/return", new { returnedOn = "2026-11-02", version = returned.Version });

        var loans = Data(await DashboardAsync(), "kegs").GetProperty("loans");

        Canon(loans).ShouldBe(Canon(await GetJsonAsync("/api/keg-loans?open=true")));
        loans.EnumerateArray().Select(l => Str(l, "borrower")).Order().ShouldBe(["Fine", "Late"]);
        loans.EnumerateArray().Single(l => Str(l, "borrower") == "Late").GetProperty("overdue").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Competitions_show_deadlines_in_the_next_sixty_days_and_boty_matches_the_competition_module()
    {
        await PostAsync("/api/competitions", new { name = "Soon Cup", shippingDeadline = "2026-12-01", entryDeadline = "2026-11-25", countsTowardBoty = true });
        await PostAsync("/api/competitions", new { name = "Far Cup", shippingDeadline = "2027-03-01", countsTowardBoty = true });
        await PostAsync("/api/competitions", new { name = "Past Cup", shippingDeadline = "2026-11-01", countsTowardBoty = true });

        var competitions = Data(await DashboardAsync(), "competitions");

        var labels = competitions.GetProperty("deadlines").EnumerateArray().Select(d => Str(d, "label")).ToList();
        labels.ShouldContain("Entries close: Soon Cup");
        labels.ShouldContain("Ship by: Soon Cup");
        labels.ShouldNotContain("Ship by: Far Cup");
        labels.ShouldNotContain("Ship by: Past Cup");
        Canon(competitions.GetProperty("boty")).ShouldBe(Canon(await GetJsonAsync("/api/boty")));
    }

    [Fact]
    public async Task Batches_in_progress_come_with_their_latest_reading_and_the_rest_are_left_out()
    {
        await SyncAsync();

        var batches = Data(await DashboardAsync(), "batches").GetProperty("batches").EnumerateArray().ToList();

        batches.ShouldNotBeEmpty();
        foreach (var status in batches.Select(b => Str(b.GetProperty("batch"), "status")).Distinct())
            new[] { "Brewing", "Conditioning", "Fermenting" }.ShouldContain(status);
        var fermenting = batches.Single(b => Str(b.GetProperty("batch"), "id") == FermentingId);
        var detail = await GetJsonAsync($"/api/brewfather/batches/{FermentingId}");
        Canon(fermenting.GetProperty("batch")).ShouldBe(Canon(detail.GetProperty("batch")));
        var readings = detail.GetProperty("readings").GetProperty("rows");
        fermenting.GetProperty("readingCount").GetInt32().ShouldBe(readings.GetArrayLength());
        if (readings.GetArrayLength() > 0) Canon(fermenting.GetProperty("latest")).ShouldBe(Canon(readings.EnumerateArray().Last()));
    }

    [Fact]
    public async Task When_brewfather_is_down_the_provider_says_so_and_the_cached_batches_still_show()
    {
        await SyncAsync();
        var before = Data(await DashboardAsync(), "batches").GetProperty("batches").GetArrayLength();
        before.ShouldBeGreaterThan(0);
        Stub.FailAll = () => new HttpResponseMessage(HttpStatusCode.BadGateway);
        Clock.Advance(TimeSpan.FromHours(3));
        await SyncAsync();

        var dashboard = await DashboardAsync();

        var provider = Data(dashboard, "providers").EnumerateArray().Single(p => Str(p, "id") == "brewfather");
        Str(provider, "state").ShouldNotBe("healthy");
        provider.GetProperty("lastSuccessAt").ValueKind.ShouldNotBe(JsonValueKind.Null);
        Data(dashboard, "batches").GetProperty("batches").GetArrayLength().ShouldBe(before);
    }

    [Fact]
    public async Task Reading_the_dashboard_writes_nothing()
    {
        await using var db = Factory.NewDb();
        var before = db.AuditLog.Count();

        await DashboardAsync();
        await DashboardAsync();

        db.AuditLog.Count().ShouldBe(before);
    }
}
