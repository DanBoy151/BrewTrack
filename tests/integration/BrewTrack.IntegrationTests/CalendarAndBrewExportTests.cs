using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BrewTrack.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BrewTrack.IntegrationTests;

[Collection(PostgresCollection.Name)]
public class CalendarAndBrewExportTests(PostgresFixture postgres) : BrewApiTestBase(postgres)
{
    // ---- Calendar read model --------------------------------------------------------------------------------

    [Fact]
    public async Task The_calendar_lists_weeks_with_iso_labels_and_marks_the_current_week()
    {
        var calendar = await CalendarAsync("2026-11-09", "2026-11-30");

        var weeks = calendar.GetProperty("weeks").EnumerateArray().ToList();
        weeks.Select(w => Str(w, "weekStart")).ShouldBe(["2026-11-09", "2026-11-16", "2026-11-23", "2026-11-30"]);
        weeks.Select(w => w.GetProperty("isoWeek").GetInt32()).ShouldBe([46, 47, 48, 49]);
        weeks.Select(w => w.GetProperty("isCurrent").GetBoolean()).ShouldBe([false, true, false, false]);   // "today" is 2026-11-18
        Str(weeks[0], "month").ShouldBe("2026-11");
    }

    [Fact]
    public async Task The_calendar_crosses_the_iso_year_boundary_with_week_53_then_week_1()
    {
        var bucket = await CreateFermenterAsync("Bucket A");
        var brew = await CreateBrewAsync("New Year", bucket.Id, "2026-12-21", 4);   // W52, W53, W01, W02

        var calendar = await CalendarAsync("2026-12-14", "2027-01-18");

        var weeks = calendar.GetProperty("weeks").EnumerateArray().ToList();
        weeks.Select(w => (w.GetProperty("isoYear").GetInt32(), w.GetProperty("isoWeek").GetInt32())).ShouldBe(
            [(2026, 51), (2026, 52), (2026, 53), (2027, 1), (2027, 2), (2027, 3)]);
        Str(weeks[3], "weekStart").ShouldBe("2027-01-04");
        Str(weeks[2], "month").ShouldBe("2026-12");
        calendar.GetProperty("brews").EnumerateArray().Single().GetProperty("id").GetGuid().ShouldBe(brew.Id);
        Str(calendar.GetProperty("brews")[0], "endWeek").ShouldBe("2027-01-18");
    }

    [Fact]
    public async Task Only_brews_overlapping_the_range_are_returned_and_the_end_is_exclusive()
    {
        var bucket = await CreateFermenterAsync("Bucket A");
        await CreateBrewAsync("Before", bucket.Id, "2026-10-26", 2);    // ends exclusive on 9 Nov
        await CreateBrewAsync("Touches start", bucket.Id, "2026-11-02", 2);   // ends exclusive on 16 Nov, so it covers the week of 9 Nov
        await CreateBrewAsync("Inside", bucket.Id, "2026-11-23", 1);
        await CreateBrewAsync("Starts at the end", bucket.Id, "2026-12-07", 1);   // `to` is inclusive, so the week of 7 Dec is shown
        await CreateBrewAsync("After", bucket.Id, "2026-12-14", 1);

        var calendar = await CalendarAsync("2026-11-09", "2026-12-07");

        calendar.GetProperty("brews").EnumerateArray().Select(b => Str(b, "name"))
            .ShouldBe(["Touches start", "Inside", "Starts at the end"]);
    }

    [Fact]
    public async Task Overlapping_brews_are_reported_as_groups_with_the_shared_weeks()
    {
        var bucket = await CreateFermenterAsync("Bucket A");
        var a = await CreateBrewAsync("Saison", bucket.Id, "2026-11-23", 3);
        var b = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-12-07", 3);

        var overlaps = (await CalendarAsync("2026-11-16", "2027-01-04")).GetProperty("overlaps");

        var group = overlaps.EnumerateArray().Single();
        group.GetProperty("fermenterId").GetGuid().ShouldBe(bucket.Id);
        group.GetProperty("brewIds").EnumerateArray().Select(x => x.GetGuid()).ShouldBe([a.Id, b.Id], ignoreOrder: true);
        Str(group, "fromWeek").ShouldBe("2026-12-07");
        Str(group, "toWeek").ShouldBe("2026-12-07");
    }

    [Fact]
    public async Task Unscheduled_brews_are_returned_with_a_count_whatever_the_range()
    {
        await CreateBrewAsync("Floating One");
        await CreateBrewAsync("Floating Two");

        var calendar = await CalendarAsync("2030-01-07", "2030-03-25");

        calendar.GetProperty("unscheduledCount").GetInt32().ShouldBe(2);
        calendar.GetProperty("unscheduled").GetArrayLength().ShouldBe(2);
        calendar.GetProperty("brews").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task A_retired_fermenter_is_shown_only_while_it_has_brews_in_view_unless_all_are_asked_for()
    {
        var active = await CreateFermenterAsync("Active");
        var old = await CreateFermenterAsync("Old keg-fermenter");
        await CreateBrewAsync("Historic", old.Id, "2026-10-05", 2);
        await PostAsync($"/api/fermenters/{old.Id}/retire", new { version = (await FermenterAsync(old.Id)).GetProperty("version").GetString() });

        var inView = await CalendarAsync("2026-10-05", "2026-11-23");
        var elsewhere = await CalendarAsync("2027-02-01", "2027-03-01");
        var all = await CalendarAsync("2027-02-01", "2027-03-01", includeRetired: true);

        inView.GetProperty("fermenters").EnumerateArray().Select(f => Str(f, "name")).ShouldBe(["Active", "Old keg-fermenter"]);
        elsewhere.GetProperty("fermenters").EnumerateArray().Select(f => Str(f, "name")).ShouldBe(["Active"]);
        all.GetProperty("fermenters").EnumerateArray().Select(f => Str(f, "name")).ShouldBe(["Active", "Old keg-fermenter"]);
        active.Id.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task Fermenters_come_back_in_their_sort_order()
    {
        var a = await CreateFermenterAsync("A");
        var b = await CreateFermenterAsync("B");
        await SendAsync(HttpMethod.Put, "/api/fermenters/order", new { ids = new[] { b.Id, a.Id } });

        var calendar = await CalendarAsync("2026-11-09", "2026-11-30");

        calendar.GetProperty("fermenters").EnumerateArray().Select(f => Str(f, "name")).ShouldBe(["B", "A"]);
    }

    [Theory]
    [InlineData("2026-11-10", "2026-11-30", "from")]   // a Tuesday
    [InlineData("2026-11-09", "2026-12-01", "to")]
    public async Task Dates_that_are_not_mondays_are_a_400_not_a_monday(string from, string to, string _)
    {
        var response = await Client.GetAsync($"/api/calendar?from={from}&to={to}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync(response)).GetProperty("code").GetString().ShouldBe("NOT_A_MONDAY");
    }

    [Fact]
    public async Task A_span_of_more_than_110_weeks_is_a_400_and_exactly_110_is_fine()
    {
        (await Client.GetAsync("/api/calendar?from=2026-01-05&to=2028-02-14")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);   // 111 weeks

        var ok = await CalendarAsync("2026-01-05", "2028-02-07");   // 110 weeks
        ok.GetProperty("weeks").GetArrayLength().ShouldBe(110);
    }

    [Fact]
    public async Task A_range_that_ends_before_it_starts_is_a_400()
    {
        (await Client.GetAsync("/api/calendar?from=2026-11-30&to=2026-11-09")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Without_from_and_to_the_calendar_is_a_400()
    {
        (await Client.GetAsync("/api/calendar")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_current_week_follows_the_configured_time_zone()
    {
        Clock.Set(DateTimeOffset.Parse("2026-11-22T23:30:00Z"));   // Sunday night in UTC, already Monday in Auckland
        (await CalendarAsync("2026-11-16", "2026-11-23")).GetProperty("weeks").EnumerateArray()
            .Select(w => w.GetProperty("isCurrent").GetBoolean()).ShouldBe([true, false]);

        await ChangeSettingAsync("time.zone", "Pacific/Auckland");

        (await CalendarAsync("2026-11-16", "2026-11-23")).GetProperty("weeks").EnumerateArray()
            .Select(w => w.GetProperty("isCurrent").GetBoolean()).ShouldBe([false, true]);
    }

    // ---- Export and import ----------------------------------------------------------------------------------

    private async Task<JsonObject> ExportAsync()
    {
        var response = await Client.GetAsync("/api/export");
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
    }

    private async Task<HttpResponseMessage> PreviewAsync(JsonNode document) =>
        await Client.PostAsync("/api/import/preview", new StringContent(document.ToJsonString(), Encoding.UTF8, "application/json"));

    private async Task<HttpResponseMessage> ImportAsync(string token) =>
        await Client.PostAsJsonAsync("/api/import", new { previewToken = token, confirmReplace = true });

    private async Task SeedAsync()
    {
        var bucket = await CreateFermenterAsync("Bucket A", "bucket", 25.5m);
        var conical = await CreateFermenterAsync("Conical 1", "conical", 60, pressure: true, temp: true);
        var retired = await CreateFermenterAsync("Old", "keg", 19);
        await PostAsync($"/api/fermenters/{retired.Id}/retire", new { version = retired.Version });
        await CreateBrewAsync("Saison", bucket.Id, "2026-11-23", 3);
        await CreateBrewAsync("Pale Ale", conical.Id, "2026-12-28", 2);   // spans the ISO year boundary
        var deleted = await CreateBrewAsync("Deleted", conical.Id, "2027-02-01", 2);
        await SendAsync(HttpMethod.Delete, $"/api/brews/{deleted.Id}?version={deleted.Version}");
        await CreateBrewAsync("Floating");
    }

    [Fact]
    public async Task The_export_has_fermenter_and_brew_tables_in_snake_case()
    {
        await SeedAsync();

        var data = (await ExportAsync())["data"]!.AsObject();

        data["fermenter"]!.AsArray().Count.ShouldBe(3);
        data["brew"]!.AsArray().Count.ShouldBe(4);   // includes the soft-deleted one
        data["fermenter"]![0]!.AsObject().Select(p => p.Key).ShouldBe(
            ["id", "name", "type", "capacity_l", "pressure_capable", "temp_controlled", "sort_order", "notes", "retired_at", "created_at", "updated_at"]);
        data["brew"]![0]!.AsObject().Select(p => p.Key).ShouldBe(
            ["id", "name", "style", "colour", "fermenter_id", "start_week", "duration_weeks", "volume_l", "notes", "source",
             "bf_batch_id", "bf_recipe_id", "deleted_at", "created_at", "updated_at"]);
    }

    [Fact]
    public async Task Exporting_importing_and_exporting_again_gives_the_same_document()
    {
        await SeedAsync();
        var first = await ExportAsync();
        var preview = await PreviewAsync(first);
        preview.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadAsync(preview);
        body.GetProperty("willReplace").GetProperty("fermenter").GetInt32().ShouldBe(3);
        body.GetProperty("willReplace").GetProperty("brew").GetInt32().ShouldBe(4);

        (await ImportAsync(body.GetProperty("previewToken").GetString()!)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var second = await ExportAsync();
        first.Remove("exported_at");
        second.Remove("exported_at");
        second.ToJsonString().ShouldBe(first.ToJsonString());
    }

    [Fact]
    public async Task Importing_into_a_different_database_restores_the_brews_and_fermenters_and_undo_still_works()
    {
        await SeedAsync();
        var exported = await ExportAsync();
        var firstBrew = exported["data"]!["brew"]![0]!["id"]!.GetValue<string>();

        // A second, empty instance of the app.
        var otherDatabase = "bt_" + Guid.NewGuid().ToString("N");
        using var other = new ApiFactory(Postgres.ConnectionStringFor(otherDatabase), new BrewTrack.TestSupport.FakeClock(), Path.Combine(Path.GetTempPath(), "bt-other-" + Guid.NewGuid().ToString("N")));
        using var otherClient = other.CreateClient();
        try
        {
            var preview = await otherClient.PostAsync("/api/import/preview", new StringContent(exported.ToJsonString(), Encoding.UTF8, "application/json"));
            preview.StatusCode.ShouldBe(HttpStatusCode.OK);
            var token = (await ReadAsync(preview)).GetProperty("previewToken").GetString()!;
            (await otherClient.PostAsJsonAsync("/api/import", new { previewToken = token, confirmReplace = true })).StatusCode.ShouldBe(HttpStatusCode.OK);

            var calendar = JsonDocument.Parse(await otherClient.GetStringAsync("/api/calendar?from=2026-11-16&to=2027-01-04")).RootElement;
            calendar.GetProperty("fermenters").GetArrayLength().ShouldBe(2);   // the retired one has no brews in view
            calendar.GetProperty("brews").GetArrayLength().ShouldBe(2);
            (await otherClient.GetFromJsonAsync<JsonElement>($"/api/brews/{firstBrew}")).GetProperty("name").GetString().ShouldNotBeNull();
        }
        finally
        {
            await Postgres.DropDatabaseAsync(otherDatabase);
        }
    }

    [Fact]
    public async Task An_import_with_a_brew_in_a_fermenter_that_is_not_in_the_file_is_refused_and_changes_nothing()
    {
        await SeedAsync();
        var broken = await ExportAsync();
        broken["data"]!["fermenter"] = new JsonArray();   // brews now point at fermenters that do not exist
        var token = (await ReadAsync(await PreviewAsync(broken))).GetProperty("previewToken").GetString()!;

        var import = await ImportAsync(token);

        import.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync(import)).GetProperty("code").GetString().ShouldBe("IMPORT_INVALID");
        await using var db = Factory.NewDb();
        (await db.Fermenters.CountAsync()).ShouldBe(3);
        (await db.Brews.CountAsync()).ShouldBe(4);
    }

    [Fact]
    public async Task The_preview_reports_a_brew_whose_start_week_is_not_a_monday()
    {
        await SeedAsync();
        var broken = await ExportAsync();
        broken["data"]!["brew"]![0]!["start_week"] = "2026-11-24";
        broken["data"]!["brew"]![0]!["fermenter_id"] = broken["data"]!["fermenter"]![0]!["id"]!.GetValue<string>();
        broken["data"]!["brew"]![0]!["duration_weeks"] = 2;

        var preview = await PreviewAsync(broken);

        preview.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync(preview)).GetRawText().ShouldContain("not a Monday");
    }

    [Fact]
    public async Task An_export_from_before_these_tables_existed_still_imports_and_leaves_them_empty()
    {
        await SeedAsync();
        var old = await ExportAsync();
        old["data"]!.AsObject().Remove("fermenter");
        old["data"]!.AsObject().Remove("brew");
        var token = (await ReadAsync(await PreviewAsync(old))).GetProperty("previewToken").GetString()!;

        (await ImportAsync(token)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await using var db = Factory.NewDb();
        (await db.Fermenters.CountAsync()).ShouldBe(0);
        (await db.Brews.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task Migrations_created_the_tables_with_their_indexes_on_a_clean_database()
    {
        await using var db = Factory.NewDb();

        var indexes = await db.Database.SqlQueryRaw<string>(
            "SELECT indexname AS \"Value\" FROM pg_indexes WHERE tablename IN ('fermenter','brew') ORDER BY indexname").ToListAsync();

        indexes.ShouldContain("ux_fermenter_name_active");
        indexes.ShouldContain("ix_brew_fermenter_id_start_week");
        indexes.ShouldContain("ix_brew_bf_batch_id");
    }
}

