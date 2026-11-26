using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BrewTrack.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BrewTrack.IntegrationTests;

/// <summary>
/// Competitions, entries, results, Brewer of the Year, the calendar's deadline layer, notifications and export through the real
/// API and database (Implementation Plan, stage 4). The clock is fixed at Wednesday 2026-11-18.
/// </summary>
[Collection(PostgresCollection.Name)]
public class CompetitionApiTests(PostgresFixture postgres) : KegApiTestBase(postgres)
{
    private const string FermentingBatch = "id-0050";

    private async Task<Reply> CreateCompetitionAsync(string name = "State Championships", string? shipping = "2026-12-18", string? judging = "2027-01-09",
        bool countsTowardBoty = true, string? conditionBy = null, string? brewBy = null, string? entryDeadline = null, int? maxEntries = null)
    {
        var reply = await PostAsync("/api/competitions", new
        {
            name, shippingDeadline = shipping, judgingDate = judging, countsTowardBoty, conditionBy, brewBy, entryDeadline, maxEntries,
        });
        reply.Status.ShouldBe(HttpStatusCode.Created, reply.Body.GetRawText());
        return reply;
    }

    private async Task<Reply> EnterAsync(Reply competition, Reply brew, string? category = "Pale Ale")
    {
        var reply = await PostAsync("/api/competition-entries", new { competitionId = competition.Id, brewId = brew.Id, category });
        reply.Status.ShouldBe(HttpStatusCode.Created, reply.Body.GetRawText());
        return reply;
    }

    private async Task<Reply> ResultAsync(Reply entry, string? medal, int? placing = null, decimal? score = null) =>
        await SendAsync(HttpMethod.Put, $"/api/competition-entries/{entry.Id}/result", new { medal, placing, score, version = entry.Version });

    private async Task<Reply> JudgeAsync(Reply entry, string medal)
    {
        var reply = await ResultAsync(entry, medal);
        reply.Status.ShouldBe(HttpStatusCode.OK, reply.Body.GetRawText());
        return reply;
    }

    private async Task<JsonElement> CompetitionAsync(Guid id) => await GetJsonAsync($"/api/competitions/{id}");

    private static string D(JsonElement e, string name) => e.GetProperty(name).GetString()!;

    // ---- Competitions and the deadline chain ------------------------------------------------------------------

    [Fact]
    public async Task A_competition_proposes_brew_by_and_condition_by_from_the_shipping_deadline()
    {
        var competition = await CreateCompetitionAsync();

        competition.Data.GetProperty("conditionBy").GetString().ShouldBe("2026-11-27");
        competition.Data.GetProperty("brewBy").GetString().ShouldBe("2026-11-06");
        competition.Data.GetProperty("conditionByIsManual").GetBoolean().ShouldBeFalse();
        competition.Data.GetProperty("seasonYear").GetInt32().ShouldBe(2027);
        (await AuditOfAsync(competition.CommandId)).ShouldBe([("competition", "create")]);
    }

    [Fact]
    public async Task Changing_the_lead_weeks_setting_moves_the_calculated_dates_on_the_next_read()
    {
        var competition = await CreateCompetitionAsync();

        await ChangeSettingAsync("competition.condition_lead_weeks", 2);

        var read = await CompetitionAsync(competition.Id);
        D(read, "conditionBy").ShouldBe("2026-12-04");
        D(read, "brewBy").ShouldBe("2026-11-13");
    }

    [Fact]
    public async Task A_changed_shipping_date_moves_calculated_dates_while_a_typed_date_stays_until_reset()
    {
        var competition = await CreateCompetitionAsync(conditionBy: "2026-12-01");
        competition.Data.GetProperty("conditionByIsManual").GetBoolean().ShouldBeTrue();

        var moved = await SendAsync(HttpMethod.Put, $"/api/competitions/{competition.Id}", new
        {
            name = "State Championships", shippingDeadline = "2027-01-01", judgingDate = "2027-01-09", conditionBy = "2026-12-01", version = competition.Version,
        });
        moved.Status.ShouldBe(HttpStatusCode.OK, moved.Body.GetRawText());
        D(moved.Data, "conditionBy").ShouldBe("2026-12-01");          // typed: stays
        D(moved.Data, "proposedConditionBy").ShouldBe("2026-12-11");
        D(moved.Data, "brewBy").ShouldBe("2026-11-10");               // calculated from the condition-by that applies

        var reset = await PostAsync($"/api/competitions/{competition.Id}/reset-deadlines", new { fields = new[] { "conditionBy" }, version = moved.Version });
        reset.Status.ShouldBe(HttpStatusCode.OK, reset.Body.GetRawText());
        D(reset.Data, "conditionBy").ShouldBe("2026-12-11");
        reset.Data.GetProperty("conditionByIsManual").GetBoolean().ShouldBeFalse();
        D(reset.Data, "brewBy").ShouldBe("2026-11-20");
    }

    [Theory]
    [InlineData("", "https://example.org", "AUD")]
    [InlineData("Comp", "ftp://example.org", "AUD")]
    [InlineData("Comp", "https://example.org", "AUSTRALIA")]
    public async Task A_competition_with_bad_fields_is_a_400_that_changes_nothing(string name, string website, string currency)
    {
        var reply = await PostAsync("/api/competitions", new { name, website, feeCurrency = currency });

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        reply.Code.ShouldBe("VALIDATION_FAILED");
        (await GetJsonAsync("/api/competitions")).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Editing_a_competition_with_an_old_version_is_a_conflict_that_changes_nothing()
    {
        var competition = await CreateCompetitionAsync();
        (await SendAsync(HttpMethod.Put, $"/api/competitions/{competition.Id}", new { name = "Renamed", shippingDeadline = "2026-12-18", version = competition.Version })).Status.ShouldBe(HttpStatusCode.OK);

        var stale = await SendAsync(HttpMethod.Put, $"/api/competitions/{competition.Id}", new { name = "Other", shippingDeadline = "2026-12-18", version = competition.Version });

        stale.Status.ShouldBe(HttpStatusCode.Conflict);
        stale.Code.ShouldBe("CONCURRENCY_CONFLICT");
        D(await CompetitionAsync(competition.Id), "name").ShouldBe("Renamed");
    }

    [Fact]
    public async Task Archiving_hides_a_competition_from_the_list_and_restoring_brings_it_back_and_both_are_undoable()
    {
        var competition = await CreateCompetitionAsync();

        var retired = await PostAsync($"/api/competitions/{competition.Id}/retire", new { version = competition.Version });
        retired.Status.ShouldBe(HttpStatusCode.OK);
        (await GetJsonAsync("/api/competitions")).GetArrayLength().ShouldBe(0);
        (await GetJsonAsync("/api/competitions?includeRetired=true")).GetArrayLength().ShouldBe(1);

        (await UndoAsync(retired.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        (await GetJsonAsync("/api/competitions")).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task Undoing_a_competition_create_is_refused_once_it_has_an_entry()
    {
        var competition = await CreateCompetitionAsync();
        var brew = await CreateBrewAsync("Pale Ale");
        await EnterAsync(competition, brew);

        var undo = await UndoAsync(competition.CommandId);

        undo.Status.ShouldBe(HttpStatusCode.Conflict);
        (await GetJsonAsync("/api/competitions")).GetArrayLength().ShouldBe(1);
    }

    // ---- Entries ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_beer_can_be_entered_in_several_competitions_and_a_competition_can_take_several_entries()
    {
        var one = await CreateCompetitionAsync("One");
        var two = await CreateCompetitionAsync("Two");
        var pale = await CreateBrewAsync("Pale Ale");
        var stout = await CreateBrewAsync("Stout");

        await EnterAsync(one, pale, "Pale");
        await EnterAsync(one, stout, "Stout");
        await EnterAsync(two, pale, "Pale");

        (await GetJsonAsync($"/api/competition-entries?competitionId={one.Id}")).GetArrayLength().ShouldBe(2);
        (await GetJsonAsync($"/api/competition-entries?brewId={pale.Id}")).GetArrayLength().ShouldBe(2);
        D(await CompetitionAsync(one.Id), "name").ShouldBe("One");
        (await CompetitionAsync(one.Id)).GetProperty("entryCount").GetInt32().ShouldBe(2);
    }

    [Fact]
    public async Task Entering_past_the_limit_a_duplicate_or_after_the_deadline_warns_but_saves()
    {
        var competition = await CreateCompetitionAsync(maxEntries: 1, entryDeadline: "2026-11-01");
        var brew = await CreateBrewAsync("Pale Ale");
        await EnterAsync(competition, brew, "Pale");

        var second = await EnterAsync(competition, brew, "pale");

        second.WarningCodes.ShouldContain("COMPETITION_ENTRY_LIMIT");
        second.WarningCodes.ShouldContain("ENTRY_DUPLICATE");
        second.WarningCodes.ShouldContain("ENTRY_DEADLINE_PASSED");
    }

    [Fact]
    public async Task An_entry_needs_exactly_one_of_a_brew_or_a_batch()
    {
        var competition = await CreateCompetitionAsync();
        var brew = await CreateBrewAsync("Pale Ale");

        (await PostAsync("/api/competition-entries", new { competitionId = competition.Id })).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await PostAsync("/api/competition-entries", new { competitionId = competition.Id, brewId = brew.Id, bfBatchId = FermentingBatch })).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await PostAsync("/api/competition-entries", new { competitionId = Guid.NewGuid(), brewId = brew.Id })).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_competition_with_categories_only_takes_entries_in_the_categories_and_styles_it_set_up()
    {
        var categories = new[]
        {
            new { name = "Pale Ales", styles = new[] { "18B American Pale Ale", "12C English IPA" } },
            new { name = "Dark Beers", styles = new[] { "20B American Stout" } },
        };
        var created = await PostAsync("/api/competitions", new { name = "Categorised", shippingDeadline = "2026-12-18", categories });
        created.Status.ShouldBe(HttpStatusCode.Created, created.Body.GetRawText());
        created.Data.GetProperty("categories").GetArrayLength().ShouldBe(2);
        created.Data.GetProperty("categories")[0].GetProperty("styles")[1].GetString().ShouldBe("12C English IPA");
        var brew = await CreateBrewAsync("Pale Ale");

        var entered = await PostAsync("/api/competition-entries",
            new { competitionId = created.Id, brewId = brew.Id, category = "pale ales", style = "12C English IPA" });
        entered.Status.ShouldBe(HttpStatusCode.Created, entered.Body.GetRawText());
        entered.Data.GetProperty("style").GetString().ShouldBe("12C English IPA");

        var wrongCategory = await PostAsync("/api/competition-entries", new { competitionId = created.Id, brewId = brew.Id, category = "Sours" });
        wrongCategory.Status.ShouldBe(HttpStatusCode.BadRequest);
        wrongCategory.Body.GetProperty("errors").TryGetProperty("category", out _).ShouldBeTrue();
        var wrongStyle = await PostAsync("/api/competition-entries",
            new { competitionId = created.Id, brewId = brew.Id, category = "Dark Beers", style = "12C English IPA" });
        wrongStyle.Status.ShouldBe(HttpStatusCode.BadRequest);
        wrongStyle.Body.GetProperty("errors").TryGetProperty("style", out _).ShouldBeTrue();

        // A competition without categories still takes free text.
        var free = await CreateCompetitionAsync("Free text");
        (await EnterAsync(free, brew, "Anything")).Status.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Categories_are_cleaned_and_an_entry_can_still_be_judged_after_its_category_is_removed()
    {
        var created = await PostAsync("/api/competitions", new
        {
            name = "Cleaned", shippingDeadline = "2026-12-18",
            categories = new[] { new { name = " Lagers ", styles = new[] { " 5D German Pils ", "5d german pils", "" } } },
        });
        created.Status.ShouldBe(HttpStatusCode.Created, created.Body.GetRawText());
        var stored = created.Data.GetProperty("categories");
        stored.GetArrayLength().ShouldBe(1);
        stored[0].GetProperty("name").GetString().ShouldBe("Lagers");
        stored[0].GetProperty("styles").GetArrayLength().ShouldBe(1);

        var brew = await CreateBrewAsync("Pils");
        var entry = await PostAsync("/api/competition-entries", new { competitionId = created.Id, brewId = brew.Id, category = "Lagers", style = "5D German Pils" });
        entry.Status.ShouldBe(HttpStatusCode.Created, entry.Body.GetRawText());

        var changed = await SendAsync(HttpMethod.Put, $"/api/competitions/{created.Id}", new
        {
            name = "Cleaned", shippingDeadline = "2026-12-18", categories = new[] { new { name = "Ales", styles = new[] { "18B American Pale Ale" } } },
            version = created.Version,
        });
        changed.Status.ShouldBe(HttpStatusCode.OK, changed.Body.GetRawText());

        (await ResultAsync(entry, "gold")).Status.ShouldBe(HttpStatusCode.OK);
        var twice = await PostAsync("/api/competitions", new
        {
            name = "Twice", categories = new[] { new { name = "Lagers", styles = Array.Empty<string>() }, new { name = "lagers", styles = Array.Empty<string>() } },
        });
        twice.Status.ShouldBe(HttpStatusCode.BadRequest);
        var blank = await PostAsync("/api/competitions", new { name = "Blank", categories = new[] { new { name = " ", styles = Array.Empty<string>() } } });
        blank.Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Entering_a_cached_batch_creates_a_brew_once_and_undo_removes_both()
    {
        (await PostAsync("/api/integrations/brewfather/refresh?wait=true")).Status.ShouldBe(HttpStatusCode.OK);
        var one = await CreateCompetitionAsync("One");
        var two = await CreateCompetitionAsync("Two");

        var first = await PostAsync("/api/competition-entries", new { competitionId = one.Id, bfBatchId = FermentingBatch });
        first.Status.ShouldBe(HttpStatusCode.Created, first.Body.GetRawText());
        (await AuditOfAsync(first.CommandId)).ShouldBe([("brew", "create"), ("competition_entry", "create")]);

        var second = await PostAsync("/api/competition-entries", new { competitionId = two.Id, bfBatchId = FermentingBatch });
        (await AuditOfAsync(second.CommandId)).ShouldBe([("competition_entry", "create")]);   // the brew already exists
        first.Data.GetProperty("brewId").GetGuid().ShouldBe(second.Data.GetProperty("brewId").GetGuid());
        (await GetJsonAsync("/api/brews")).GetArrayLength().ShouldBe(1);

        (await UndoAsync(first.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        (await GetJsonAsync($"/api/competition-entries?competitionId={one.Id}")).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task An_unknown_batch_is_a_404_and_creates_nothing()
    {
        var competition = await CreateCompetitionAsync();

        var reply = await PostAsync("/api/competition-entries", new { competitionId = competition.Id, bfBatchId = "nope" });

        reply.Status.ShouldBe(HttpStatusCode.NotFound);
        (await GetJsonAsync("/api/competition-entries")).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Scoresheet_links_are_added_and_removed_and_duplicates_are_refused()
    {
        var competition = await CreateCompetitionAsync();
        var entry = await EnterAsync(competition, await CreateBrewAsync("Pale Ale"));

        var link = await PostAsync("/api/scoresheet-links", new { entryId = entry.Id, url = "https://drive.google.com/file/d/abc/view", title = "Judge 1" });
        link.Status.ShouldBe(HttpStatusCode.Created, link.Body.GetRawText());
        (await PostAsync("/api/scoresheet-links", new { entryId = entry.Id, url = "https://drive.google.com/file/d/abc/view" })).Code.ShouldBe("SCORESHEET_EXISTS");
        (await PostAsync("/api/scoresheet-links", new { entryId = entry.Id, url = "javascript:alert(1)" })).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await GetJsonAsync($"/api/competition-entries/{entry.Id}")).GetProperty("scoresheets").GetArrayLength().ShouldBe(1);

        var removed = await SendAsync(HttpMethod.Delete, $"/api/scoresheet-links/{link.Id}");
        removed.Status.ShouldBe(HttpStatusCode.OK);
        (await GetJsonAsync($"/api/competition-entries/{entry.Id}")).GetProperty("scoresheets").GetArrayLength().ShouldBe(0);
        (await UndoAsync(removed.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        (await GetJsonAsync($"/api/competition-entries/{entry.Id}")).GetProperty("scoresheets").GetArrayLength().ShouldBe(1);
    }

    // ---- Results, the medal tally and Brewer of the Year ------------------------------------------------------

    [Fact]
    public async Task A_result_marks_the_entry_judged_and_clearing_it_goes_back_to_entered()
    {
        var competition = await CreateCompetitionAsync();
        var entry = await EnterAsync(competition, await CreateBrewAsync("Pale Ale"));

        var judged = await ResultAsync(entry, "gold", 1, 44.5m);
        judged.Status.ShouldBe(HttpStatusCode.OK, judged.Body.GetRawText());
        D(judged.Data, "status").ShouldBe("judged");
        judged.Data.GetProperty("points").GetInt32().ShouldBe(3);

        var cleared = await ResultAsync(judged, null);
        D(cleared.Data, "status").ShouldBe("entered");
        cleared.Data.GetProperty("points").GetInt32().ShouldBe(0);
        (await ResultAsync(cleared, "platinum")).Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_tally_filters_by_year_and_competition_and_boty_counts_only_competitions_that_count()
    {
        var counted = await CreateCompetitionAsync("Counted", "2026-12-18", "2026-12-30");
        var aabc = await CreateCompetitionAsync("AABC", "2026-12-18", "2026-12-30", countsTowardBoty: false);
        var last = await CreateCompetitionAsync("Last Year", "2025-12-18", "2025-12-30");
        var pale = await CreateBrewAsync("Pale Ale");
        var stout = await CreateBrewAsync("Stout");

        await JudgeAsync(await EnterAsync(counted, pale), "gold");
        await JudgeAsync(await EnterAsync(counted, stout), "silver");
        await JudgeAsync(await EnterAsync(aabc, pale), "gold");
        await JudgeAsync(await EnterAsync(last, pale), "bronze");

        var all = await GetJsonAsync("/api/medals");
        all.GetProperty("totals").GetProperty("gold").GetInt32().ShouldBe(2);
        all.GetProperty("totals").GetProperty("total").GetInt32().ShouldBe(4);

        var thisYear = await GetJsonAsync("/api/medals?year=2026");
        thisYear.GetProperty("totals").GetProperty("total").GetInt32().ShouldBe(3);
        thisYear.GetProperty("years").EnumerateArray().Select(y => y.GetInt32()).ShouldBe([2026, 2025]);

        var oneCompetition = await GetJsonAsync($"/api/medals?competitionId={counted.Id}");
        oneCompetition.GetProperty("totals").GetProperty("total").GetInt32().ShouldBe(2);

        var boty = await GetJsonAsync("/api/boty?year=2026");
        boty.GetProperty("totalPoints").GetInt32().ShouldBe(3 + 2);   // the AABC gold does not count
        boty.GetProperty("entries").GetArrayLength().ShouldBe(2);
        (await GetJsonAsync("/api/boty")).GetProperty("year").GetInt32().ShouldBe(2026);   // the current season by default
        (await GetJsonAsync("/api/boty?year=2025")).GetProperty("totalPoints").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task Boty_points_follow_the_setting_and_withdrawn_entries_do_not_count()
    {
        var competition = await CreateCompetitionAsync("Counted", "2026-12-18", "2026-12-30");
        var entry = await JudgeAsync(await EnterAsync(competition, await CreateBrewAsync("Pale Ale")), "gold");
        await ChangeSettingAsync("competition.boty_points", new { gold = 10, silver = 5, bronze = 2 });

        (await GetJsonAsync("/api/boty?year=2026")).GetProperty("totalPoints").GetInt32().ShouldBe(10);

        var withdrawn = await PostAsync($"/api/competition-entries/{entry.Id}/retire", new { version = entry.Version });
        withdrawn.Status.ShouldBe(HttpStatusCode.OK);
        (await GetJsonAsync("/api/boty?year=2026")).GetProperty("totalPoints").GetInt32().ShouldBe(0);
        (await GetJsonAsync("/api/medals")).GetProperty("totals").GetProperty("total").GetInt32().ShouldBe(0);
    }

    // ---- The calendar layer -----------------------------------------------------------------------------------

    [Fact]
    public async Task The_calendar_returns_the_three_deadline_markers_in_the_right_weeks()
    {
        var competition = await CreateCompetitionAsync("State Championships", "2026-12-18");

        var calendar = await CalendarAsync("2026-11-02", "2026-12-21");
        var markers = calendar.GetProperty("layers").GetProperty("deadlines").EnumerateArray().ToList();

        markers.Select(m => (Str(m, "kind"), Str(m, "date"), Str(m, "weekStart"))).ShouldBe(
        [
            ("brew_by", "2026-11-06", "2026-11-02"),
            ("condition_by", "2026-11-27", "2026-11-23"),
            ("shipping_deadline", "2026-12-18", "2026-12-14"),
        ]);
        markers[0].GetProperty("competitionId").GetGuid().ShouldBe(competition.Id);

        var narrow = await CalendarAsync("2026-11-23", "2026-11-30");
        narrow.GetProperty("layers").GetProperty("deadlines").GetArrayLength().ShouldBe(1);   // only condition-by is in view
    }

    [Fact]
    public async Task An_archived_competition_has_no_markers()
    {
        var competition = await CreateCompetitionAsync();
        await PostAsync($"/api/competitions/{competition.Id}/retire", new { version = competition.Version });

        var calendar = await CalendarAsync("2026-11-02", "2026-12-21");

        calendar.GetProperty("layers").GetProperty("deadlines").GetArrayLength().ShouldBe(0);
    }

    // ---- Notifications ----------------------------------------------------------------------------------------

    private async Task<List<JsonElement>> NotificationsAsync(bool popups = false) =>
        (await GetJsonAsync(popups ? "/api/notifications?popups=true" : "/api/notifications")).EnumerateArray().ToList();

    [Fact]
    public async Task A_notification_is_created_at_seven_days_and_not_before_and_never_twice()
    {
        await CreateCompetitionAsync();   // condition-by is 2026-11-27, nine days after the fixed clock
        (await NotificationsAsync()).ShouldBeEmpty();

        Clock.Advance(TimeSpan.FromDays(2));   // now seven days before
        var created = await NotificationsAsync();
        created.Count.ShouldBe(1);
        Str(created[0], "kind").ShouldBe("condition_by");
        Str(created[0], "title").ShouldContain("State Championships");

        (await NotificationsAsync()).Count.ShouldBe(1);   // reading again does not duplicate it
        await using var db = Factory.NewDb();
        (await db.Notifications.CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task A_pop_up_appears_once_and_a_passed_deadline_stays_listed_without_a_pop_up()
    {
        await CreateCompetitionAsync();
        Clock.Advance(TimeSpan.FromDays(3));
        var popups = await NotificationsAsync(popups: true);
        popups.Count.ShouldBe(1);

        var shown = await PostAsync("/api/notifications/shown", new { ids = new[] { popups[0].GetProperty("id").GetGuid() } });
        shown.Status.ShouldBe(HttpStatusCode.OK);
        (await NotificationsAsync(popups: true)).ShouldBeEmpty();

        Clock.Advance(TimeSpan.FromDays(10));   // the deadline has passed
        var list = await NotificationsAsync();
        list.Count(n => Str(n, "kind") == "condition_by").ShouldBe(1);
        list.First(n => Str(n, "kind") == "condition_by").GetProperty("passed").GetBoolean().ShouldBeTrue();
        (await NotificationsAsync(popups: true)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_deadline_that_came_into_range_while_the_app_was_closed_is_shown_on_the_next_open()
    {
        await CreateCompetitionAsync();
        Clock.Advance(TimeSpan.FromDays(5));   // nobody opened the app, so nothing was evaluated yet
        await using (var db = Factory.NewDb()) (await db.Notifications.CountAsync()).ShouldBe(0);

        var popups = await NotificationsAsync(popups: true);

        popups.Count.ShouldBe(1);
    }

    [Fact]
    public async Task An_unseen_deadline_that_has_already_passed_gets_no_notification()
    {
        await CreateCompetitionAsync();
        Clock.Advance(TimeSpan.FromDays(31));   // past every date, the shipping deadline included

        (await NotificationsAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Editing_a_date_makes_a_new_notification_and_keeps_the_old_one()
    {
        var competition = await CreateCompetitionAsync();
        Clock.Advance(TimeSpan.FromDays(3));
        (await NotificationsAsync()).Count.ShouldBe(1);

        var moved = await SendAsync(HttpMethod.Put, $"/api/competitions/{competition.Id}", new
        {
            name = "State Championships", shippingDeadline = "2026-12-19", judgingDate = "2027-01-09", version = competition.Version,
        });
        moved.Status.ShouldBe(HttpStatusCode.OK, moved.Body.GetRawText());

        var list = await NotificationsAsync();
        list.Count(n => Str(n, "kind") == "condition_by").ShouldBe(2);
        list.Select(n => Str(n, "dueDate")).Where(d => d is "2026-11-27" or "2026-11-28").Count().ShouldBe(2);
    }

    [Fact]
    public async Task Package_by_and_keg_loan_return_dates_also_remind()
    {
        var fermenter = await CreateFermenterAsync("Bucket A");
        await CreateBrewAsync("Pale Ale", fermenter.Id, "2026-11-16", 1);   // the block ends Sunday 2026-11-22
        var keg = await CreateKegAsync("Keg 01");
        await LoanAsync(keg.Id, "Sam", "2026-11-10", "2026-11-24");

        var list = await NotificationsAsync();

        list.Select(n => (Str(n, "kind"), Str(n, "dueDate"))).ShouldBe(
            new[] { ("keg_loan_return", "2026-11-24"), ("package_by", "2026-11-22") }, ignoreOrder: true);
    }

    [Fact]
    public async Task An_archived_competition_gives_no_reminders()
    {
        var competition = await CreateCompetitionAsync();
        await PostAsync($"/api/competitions/{competition.Id}/retire", new { version = competition.Version });
        Clock.Advance(TimeSpan.FromDays(3));

        (await NotificationsAsync()).ShouldBeEmpty();
    }

    // ---- Export and import ------------------------------------------------------------------------------------

    [Fact]
    public async Task The_new_tables_survive_an_export_and_an_import()
    {
        var competition = await CreateCompetitionAsync();
        var entry = await JudgeAsync(await EnterAsync(competition, await CreateBrewAsync("Pale Ale")), "gold");
        await PostAsync("/api/scoresheet-links", new { entryId = entry.Id, url = "https://drive.google.com/file/d/abc/view" });
        Clock.Advance(TimeSpan.FromDays(3));
        (await NotificationsAsync()).Count.ShouldBe(1);

        var exported = JsonNode.Parse(await Client.GetStringAsync("/api/export"))!.AsObject();
        foreach (var table in new[] { "competition", "competition_entry", "scoresheet_link", "notification" })
            exported["data"]![table]!.AsArray().Count.ShouldBe(1, table);

        var preview = await Client.PostAsync("/api/import/preview", new StringContent(exported.ToJsonString(), Encoding.UTF8, "application/json"));
        preview.StatusCode.ShouldBe(HttpStatusCode.OK, await preview.Content.ReadAsStringAsync());
        var token = (await ReadAsync(preview)).GetProperty("previewToken").GetString()!;
        (await Client.PostAsJsonAsync("/api/import", new { previewToken = token, confirmReplace = true })).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await GetJsonAsync("/api/competitions")).GetArrayLength().ShouldBe(1);
        (await GetJsonAsync("/api/medals")).GetProperty("totals").GetProperty("gold").GetInt32().ShouldBe(1);
        (await GetJsonAsync($"/api/competition-entries/{entry.Id}")).GetProperty("scoresheets").GetArrayLength().ShouldBe(1);
        (await NotificationsAsync()).Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_version_1_export_is_upgraded_and_restores_with_empty_competition_tables()
    {
        var exported = JsonNode.Parse(await Client.GetStringAsync("/api/export"))!.AsObject();
        exported["format_version"] = 1;
        foreach (var table in new[] { "competition", "competition_entry", "scoresheet_link", "notification" }) exported["data"]!.AsObject().Remove(table);

        var preview = await Client.PostAsync("/api/import/preview", new StringContent(exported.ToJsonString(), Encoding.UTF8, "application/json"));

        preview.StatusCode.ShouldBe(HttpStatusCode.OK, await preview.Content.ReadAsStringAsync());
        var body = await ReadAsync(preview);
        body.GetProperty("upgradedFrom").GetInt32().ShouldBe(1);
        body.GetProperty("formatVersion").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task An_import_with_an_entry_for_a_missing_competition_is_refused_and_changes_nothing()
    {
        var competition = await CreateCompetitionAsync();
        await EnterAsync(competition, await CreateBrewAsync("Pale Ale"));
        var exported = JsonNode.Parse(await Client.GetStringAsync("/api/export"))!.AsObject();
        exported["data"]!["competition"] = new JsonArray();

        var preview = await Client.PostAsync("/api/import/preview", new StringContent(exported.ToJsonString(), Encoding.UTF8, "application/json"));
        var token = (await ReadAsync(preview)).GetProperty("previewToken").GetString()!;
        var import = await Client.PostAsJsonAsync("/api/import", new { previewToken = token, confirmReplace = true });

        import.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await GetJsonAsync("/api/competitions")).GetArrayLength().ShouldBe(1);
    }
}
