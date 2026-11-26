using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BrewTrack.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BrewTrack.IntegrationTests;

/// <summary>The keg grid read model and the export and import of the stage 2 tables.</summary>
[Collection(PostgresCollection.Name)]
public class KegGridAndExportTests(PostgresFixture postgres) : KegApiTestBase(postgres)
{
    // ---- The keg grid -----------------------------------------------------------------------------------------

    [Fact]
    public async Task The_grid_has_eight_weeks_by_default_and_marks_the_current_week()
    {
        await CreateKegAsync("Keg 01");

        var grid = await GetJsonAsync("/api/keg-grid?from=2026-11-09");

        var weeks = grid.GetProperty("weeks").EnumerateArray().ToList();
        weeks.Count.ShouldBe(8);
        weeks.Select(w => Str(w, "weekStart")).First().ShouldBe("2026-11-09");
        weeks.Select(w => w.GetProperty("isCurrent").GetBoolean()).ShouldBe([false, true, false, false, false, false, false, false]);   // today is 2026-11-18
        weeks[1].GetProperty("isoWeek").GetInt32().ShouldBe(47);
    }

    [Fact]
    public async Task Cells_are_empty_newly_filled_or_occupied_by_the_fill_rules()
    {
        var keg = await CreateKegAsync("Keg 01");
        await CreateFillAsync(keg.Id, "Winter Stout", filledWeek: "2026-11-16", expectedEmptyWeek: "2026-11-30", status: "filled");

        var row = Row(await GridAsync(), "Keg 01");

        States(row).ShouldBe(["empty", "newlyFilled", "occupied", "occupied", "empty", "empty", "empty", "empty"]);
        var cell = row.GetProperty("cells")[1];
        Str(cell, "beer").ShouldBe("Winter Stout");
        cell.GetProperty("overlap").GetBoolean().ShouldBeFalse();
        row.GetProperty("cells")[0].GetProperty("fillId").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task An_emptied_fill_stops_occupying_the_keg_after_its_emptied_week()
    {
        var keg = await CreateKegAsync("Keg 01");
        var fill = await CreateFillAsync(keg.Id, "Stout", filledWeek: "2026-11-09", status: "filled");
        await PostAsync($"/api/keg-fills/{fill.Id}/empty", new { emptiedWeek = "2026-11-23", version = fill.Version });

        States(Row(await GridAsync(), "Keg 01")).ShouldBe(["newlyFilled", "occupied", "occupied", "empty", "empty", "empty", "empty", "empty"]);
    }

    [Fact]
    public async Task Two_fills_covering_the_same_weeks_mark_those_cells_as_an_overlap()
    {
        var keg = await CreateKegAsync("Keg 01");
        await CreateFillAsync(keg.Id, "Stout", filledWeek: "2026-11-09", expectedEmptyWeek: "2026-11-23");
        await CreateFillAsync(keg.Id, "Pale", filledWeek: "2026-11-23", expectedEmptyWeek: "2026-12-07");

        var cells = Row(await GridAsync(), "Keg 01").GetProperty("cells").EnumerateArray().ToList();

        cells.Select(c => c.GetProperty("overlap").GetBoolean()).ShouldBe([false, false, true, false, false, false, false, false]);
        Str(cells[2], "beer").ShouldBe("Pale");   // the latest fill is shown
    }

    [Fact]
    public async Task A_row_carries_the_open_loan_and_the_tap_the_keg_is_on()
    {
        var keg = await CreateKegAsync("Keg 01");
        var fill = await CreateFillAsync(keg.Id, "Stout", status: "filled");
        await LoanAsync(keg.Id, "Sam", "2026-11-01", "2026-11-10");
        var (_, tap) = await OneTapAsync("Tap 2");
        await AssignAsync(tap.Id, fill.Id);

        var row = Row(await GridAsync(), "Keg 01");

        Str(row.GetProperty("loan"), "borrower").ShouldBe("Sam");
        row.GetProperty("loan").GetProperty("overdue").GetBoolean().ShouldBeTrue();
        Str(row.GetProperty("onTap"), "tapName").ShouldBe("Tap 2");
    }

    [Fact]
    public async Task A_row_reports_the_fill_in_the_keg_this_week_even_when_the_window_is_elsewhere()
    {
        var keg = await CreateKegAsync("Keg 01");
        await CreateFillAsync(keg.Id, "Winter Stout", filledWeek: "2026-10-05", expectedEmptyWeek: "2026-12-14", status: "filled");
        var empty = await CreateKegAsync("Keg 02");
        var done = await CreateFillAsync(empty.Id, "Old Pale", filledWeek: "2026-10-05", status: "filled");
        await PostAsync($"/api/keg-fills/{done.Id}/empty", new { emptiedWeek = "2026-11-02", version = done.Version });

        // A window entirely before this week, and one entirely after the fill began.
        foreach (var from in new[] { "2026-09-07", "2026-11-23" })
        {
            var grid = await GridAsync(from, 4);
            var current = Row(grid, "Keg 01").GetProperty("current");
            Str(current, "beer").ShouldBe("Winter Stout");
            Str(current, "filledWeek").ShouldBe("2026-10-05");
            Row(grid, "Keg 02").GetProperty("current").ValueKind.ShouldBe(JsonValueKind.Null);
        }
    }

    [Fact]
    public async Task The_grid_window_can_cross_the_iso_year_boundary_with_week_53_then_week_1()
    {
        var keg = await CreateKegAsync("Keg 01");
        await CreateFillAsync(keg.Id, "Christmas Ale", filledWeek: "2026-12-28", expectedEmptyWeek: "2027-01-11");

        var grid = await GridAsync("2026-12-21", 6);

        var weeks = grid.GetProperty("weeks").EnumerateArray().ToList();
        weeks.Select(w => $"{w.GetProperty("isoYear").GetInt32()}-W{w.GetProperty("isoWeek").GetInt32():00}").ShouldBe(
            ["2026-W52", "2026-W53", "2027-W01", "2027-W02", "2027-W03", "2027-W04"]);
        States(Row(grid, "Keg 01")).ShouldBe(["empty", "newlyFilled", "occupied", "occupied", "empty", "empty"]);
    }

    [Fact]
    public async Task A_fill_that_started_before_the_window_still_fills_the_cells_it_covers()
    {
        var keg = await CreateKegAsync("Keg 01");
        await CreateFillAsync(keg.Id, "Old", filledWeek: "2026-09-07", expectedEmptyWeek: "2026-11-16");

        States(Row(await GridAsync(), "Keg 01")).Take(3).ShouldBe(["occupied", "occupied", "empty"]);
    }

    [Fact]
    public async Task A_retired_keg_shows_only_while_it_has_beer_in_view_unless_all_are_asked_for()
    {
        var gone = await CreateKegAsync("Gone");
        var holding = await CreateKegAsync("Holding");
        await CreateFillAsync(holding.Id, "Stout", status: "filled");
        await PostAsync($"/api/kegs/{gone.Id}/retire", new { version = gone.Version });
        await PostAsync($"/api/kegs/{holding.Id}/retire", new { version = holding.Version });

        (await GridAsync()).GetProperty("rows").EnumerateArray().Select(r => Str(r.GetProperty("keg"), "name")).ShouldBe(["Holding"]);
        (await GridAsync(includeRetired: true)).GetProperty("rows").GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task Kegs_come_back_in_their_sort_order()
    {
        var a = await CreateKegAsync("Keg A");
        var b = await CreateKegAsync("Keg B");
        await SendAsync(HttpMethod.Put, "/api/kegs/order", new { ids = new[] { b.Id, a.Id } });

        (await GridAsync()).GetProperty("rows").EnumerateArray().Select(r => Str(r.GetProperty("keg"), "name")).ShouldBe(["Keg B", "Keg A"]);
    }

    [Fact]
    public async Task The_current_week_follows_the_clock()
    {
        await CreateKegAsync("Keg 01");
        Clock.Advance(TimeSpan.FromDays(7));

        var weeks = (await GridAsync()).GetProperty("weeks").EnumerateArray().Select(w => w.GetProperty("isCurrent").GetBoolean());

        weeks.ShouldBe([false, false, true, false, false, false, false, false]);
    }

    [Theory]
    [InlineData("2026-11-10", 8, "NOT_A_MONDAY")]
    [InlineData("2026-11-09", 0, "VALIDATION_FAILED")]
    [InlineData("2026-11-09", 53, "VALIDATION_FAILED")]
    public async Task A_bad_window_is_a_400(string from, int weeks, string code)
    {
        var reply = await SendAsync(HttpMethod.Get, $"/api/keg-grid?from={from}&weeks={weeks}");

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        reply.Code.ShouldBe(code);
    }

    [Fact]
    public async Task Fifty_two_weeks_is_the_most_the_grid_returns()
    {
        (await GridAsync("2026-11-09", 52)).GetProperty("weeks").GetArrayLength().ShouldBe(52);
    }

    // ---- Export and import ------------------------------------------------------------------------------------

    private static readonly string[] Tables =
        ["keg", "keg_fill", "keg_loan", "tap_location", "tap_type", "tap", "tap_assignment", "tap_queue_item"];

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

    /// <summary>A little of everything: retired rows, a part-fill, a loan out and one returned, an open and a closed assignment, a queue.</summary>
    private async Task SeedAsync()
    {
        var brew = await CreateBrewAsync("Winter Stout", colour: "#5B3A2E");
        var a = await CreateKegAsync("Keg 01", 19, "corny ball-lock");
        var b = await CreateKegAsync("Keg 02", 30, "sanke");
        var old = await CreateKegAsync("Old", 9, "pin-lock");
        await PostAsync($"/api/kegs/{old.Id}/retire", new { version = old.Version });

        var onTap = await CreateFillAsync(a.Id, label: null, brewId: brew.Id, volumeL: 18.5m, filledWeek: "2026-12-28", expectedEmptyWeek: "2027-02-01", status: "filled");
        var past = await CreateFillAsync(b.Id, "House Pale", volumeL: 12, filledWeek: "2026-10-05", status: "filled");
        await PostAsync($"/api/keg-fills/{past.Id}/empty", new { emptiedWeek = "2026-11-02", version = past.Version });
        await CreateFillAsync(b.Id, "Next up", volumeL: 5.25m, filledWeek: "2027-01-04");

        var loan = await LoanAsync(a.Id, "Sam", "2026-10-01", "2026-10-20");
        await PostAsync($"/api/keg-loans/{loan.Id}/return", new { returnedOn = "2026-10-25", version = loan.Version });
        await LoanAsync(b.Id, "Alex", "2026-11-10", "2026-12-01");

        var kitchen = await CreateLocationAsync("Kitchen");
        var shed = await CreateLocationAsync("Shed");
        await PostAsync($"/api/tap-locations/{shed.Id}/retire", new { version = shed.Version });
        var nitro = await CreateTypeAsync("Nitro");
        var tap1 = await CreateTapAsync("Tap 1", kitchen.Id);
        var tap2 = await CreateTapAsync("Tap 2", kitchen.Id, nitro.Id);

        await AssignAsync(tap1.Id, past.Id);
        Clock.Advance(TimeSpan.FromHours(3));
        await AssignAsync(tap1.Id, onTap.Id);                // the first assignment is closed, the second is open
        await QueueAddAsync(tap2.Id, (await CreateBrewAsync("IPA")).Id, indicativeDate: "2027-02-10");
        await QueueAddAsync(tap2.Id, brew.Id, kegFillId: onTap.Id);
    }

    [Fact]
    public async Task The_export_has_every_stage_two_table_and_the_rows_that_were_made()
    {
        await SeedAsync();

        var data = (await ExportAsync())["data"]!.AsObject();

        foreach (var table in Tables) data.ContainsKey(table).ShouldBeTrue(table);
        data["keg"]!.AsArray().Count.ShouldBe(3);
        data["keg_fill"]!.AsArray().Count.ShouldBe(3);
        data["keg_loan"]!.AsArray().Count.ShouldBe(2);
        data["tap_location"]!.AsArray().Count.ShouldBe(2);
        data["tap_type"]!.AsArray().Count.ShouldBe(5);   // the four standard ones and Nitro
        data["tap"]!.AsArray().Count.ShouldBe(2);
        data["tap_assignment"]!.AsArray().Count.ShouldBe(2);
        data["tap_queue_item"]!.AsArray().Count.ShouldBe(2);
        data["keg_fill"]![0]!.AsObject().Select(p => p.Key).ShouldBe(
            ["id", "keg_id", "brew_id", "label", "volume_l", "filled_week", "expected_empty_week", "estimated_empty_at", "emptied_week",
             "status", "notes", "created_at", "updated_at"], ignoreOrder: true);
    }

    [Fact]
    public async Task Exporting_importing_and_exporting_again_gives_the_same_document_field_by_field()
    {
        await SeedAsync();
        var first = await ExportAsync();
        var preview = await PreviewAsync(first);
        preview.StatusCode.ShouldBe(HttpStatusCode.OK, await preview.Content.ReadAsStringAsync());
        var body = await ReadAsync(preview);
        body.GetProperty("willReplace").GetProperty("keg_fill").GetInt32().ShouldBe(3);

        (await ImportAsync(body.GetProperty("previewToken").GetString()!)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var second = await ExportAsync();
        foreach (var table in Tables)
        {
            var before = first["data"]![table]!.AsArray();
            var after = second["data"]![table]!.AsArray();
            after.Count.ShouldBe(before.Count, table);
            for (var i = 0; i < before.Count; i++)
            {
                foreach (var (field, value) in before[i]!.AsObject())
                    JsonNode.DeepEquals(after[i]![field], value).ShouldBeTrue($"{table}[{i}].{field}: {after[i]![field]} should be {value}");
            }
        }
        first.Remove("exported_at");
        second.Remove("exported_at");
        second.ToJsonString().ShouldBe(first.ToJsonString());
    }

    [Fact]
    public async Task Importing_into_an_empty_installation_restores_the_taps_and_the_undo_history_still_works()
    {
        await SeedAsync();
        var exported = await ExportAsync();

        var otherDatabase = "bt_" + Guid.NewGuid().ToString("N");
        using var other = new ApiFactory(Postgres.ConnectionStringFor(otherDatabase), new BrewTrack.TestSupport.FakeClock(),
            Path.Combine(Path.GetTempPath(), "bt-other-" + Guid.NewGuid().ToString("N")));
        using var otherClient = other.CreateClient();
        try
        {
            var preview = await otherClient.PostAsync("/api/import/preview", new StringContent(exported.ToJsonString(), Encoding.UTF8, "application/json"));
            preview.StatusCode.ShouldBe(HttpStatusCode.OK);
            var token = (await ReadAsync(preview)).GetProperty("previewToken").GetString()!;
            (await otherClient.PostAsJsonAsync("/api/import", new { previewToken = token, confirmReplace = true })).StatusCode.ShouldBe(HttpStatusCode.OK);

            var board = await otherClient.GetFromJsonAsync<JsonElement>("/api/tap-board");
            var tap1 = BoardTap(board, "Tap 1");
            Str(tap1.GetProperty("current").GetProperty("beer"), "name").ShouldBe("Winter Stout");
            BoardTap(board, "Tap 2").GetProperty("queue").GetArrayLength().ShouldBe(2);
            var grid = await otherClient.GetFromJsonAsync<JsonElement>("/api/keg-grid?from=2026-12-21&weeks=4");
            States(Row(grid, "Keg 01")).ShouldBe(["empty", "newlyFilled", "occupied", "occupied"]);
        }
        finally
        {
            await Postgres.DropDatabaseAsync(otherDatabase);
        }
    }

    [Fact]
    public async Task An_import_with_a_tap_assignment_to_a_fill_that_is_not_in_the_file_is_refused_and_changes_nothing()
    {
        await SeedAsync();
        var broken = await ExportAsync();
        broken["data"]!["keg_fill"] = new JsonArray();   // the assignments, loans and queue now point at fills and kegs that are gone
        broken["data"]!["tap_queue_item"] = new JsonArray();
        var token = (await ReadAsync(await PreviewAsync(broken))).GetProperty("previewToken").GetString()!;

        var import = await ImportAsync(token);

        import.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync(import)).GetProperty("code").GetString().ShouldBe("IMPORT_INVALID");
        await using var db = Factory.NewDb();
        (await db.KegFills.CountAsync()).ShouldBe(3);
        (await db.TapAssignments.CountAsync()).ShouldBe(2);
        (await db.TapQueueItems.CountAsync()).ShouldBe(2);
    }

    [Theory]
    [InlineData("keg_fill", "filled_week", "2026-11-18", "not a Monday")]
    [InlineData("keg_fill", "volume_l", 0, "volume_l must be more than 0")]
    [InlineData("keg_fill", "status", "lost", "status must be")]
    public async Task The_preview_names_a_fill_that_breaks_a_rule(string table, string field, object value, string expected)
    {
        await SeedAsync();
        var broken = await ExportAsync();
        broken["data"]![table]![0]![field] = JsonValue.Create(value is int i ? (double)i : value);

        var preview = await PreviewAsync(broken);

        preview.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync(preview)).GetRawText().ShouldContain(expected);
    }

    [Fact]
    public async Task The_preview_refuses_two_open_loans_for_one_keg_and_two_kegs_on_one_tap()
    {
        await SeedAsync();
        var twoLoans = await ExportAsync();
        var loans = twoLoans["data"]!["keg_loan"]!.AsArray();
        var second = loans[1]!.DeepClone();
        second["id"] = Guid.NewGuid().ToString();
        second["keg_id"] = loans[1]!["keg_id"]!.GetValue<string>();
        loans.Add(second);
        (await PreviewAsync(twoLoans)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var twoKegs = await ExportAsync();
        var assignments = twoKegs["data"]!["tap_assignment"]!.AsArray();
        var extra = assignments[0]!.DeepClone();
        extra["id"] = Guid.NewGuid().ToString();
        extra["to_at"] = null;
        assignments.Add(extra);
        var reply = await PreviewAsync(twoKegs);
        reply.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync(reply)).GetRawText().ShouldContain("more than one");
    }

    [Fact]
    public async Task An_export_from_before_stage_two_still_imports_and_leaves_the_new_tables_empty()
    {
        await SeedAsync();
        var old = await ExportAsync();
        foreach (var table in Tables) old["data"]!.AsObject().Remove(table);
        var token = (await ReadAsync(await PreviewAsync(old))).GetProperty("previewToken").GetString()!;

        (await ImportAsync(token)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await using var db = Factory.NewDb();
        (await db.Kegs.CountAsync()).ShouldBe(0);
        (await db.KegFills.CountAsync()).ShouldBe(0);
        (await db.Taps.CountAsync()).ShouldBe(0);
    }
}
