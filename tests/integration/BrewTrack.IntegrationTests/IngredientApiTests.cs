using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using BrewTrack.IntegrationTests.Infrastructure;
using BrewTrack.TestSupport;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BrewTrack.IntegrationTests;

/// <summary>
/// The ingredient dashboard end to end (Implementation Plan, stage 5): a sync from the Brewfather stand-in fills the usage rows, the
/// report reads them, and a change to a group changes the report with no sync. The real Brewfather is never called.
/// </summary>
[Collection(PostgresCollection.Name)]
public partial class IngredientApiTests(PostgresFixture postgres) : BrewApiTestBase(postgres)
{
    private BrewfatherStub Stub => Factory.Stub;

    private const string CompletedId = "id-0001";      // 2026-02-05, Hazy IPA
    private const string FermentingId = "id-0050";
    private const string PlanningId = "id-0064";

    private async Task SyncAsync() =>
        (await PostAsync("/api/integrations/brewfather/refresh?wait=true")).Status.ShouldBe(HttpStatusCode.OK);

    private async Task<JsonElement> ReportAsync(int? year = null) =>
        await GetJsonAsync("/api/ingredients/report" + (year is null ? "" : $"?year={year}"));

    private static JsonElement Rows(JsonElement report, string category) => report.GetProperty("categories").GetProperty(category);

    private static JsonElement Row(JsonElement report, string category, string name) =>
        Rows(report, category).EnumerateArray().Single(r => Str(r, "name").Equals(name, StringComparison.OrdinalIgnoreCase));

    private static double Grams(JsonElement row) => row.GetProperty("totals").EnumerateArray().Single(t => Str(t, "unit") == "g").GetProperty("amount").GetDouble();

    private async Task<Reply> AssignAsync(string category, string name, Guid? groupId = null) =>
        await SendAsync(HttpMethod.Post, "/api/ingredients/aliases", new { category, name, groupId });

    // ---- A second implementation as the oracle ---------------------------------------------------------------------

    [GeneratedRegex(@"\s*[\(\[][^\d\)\]]*[\)\]]")]
    private static partial Regex Annotation();

    /// <summary>Hop grams by name, worked out directly from the stand-in's JSON with none of the app's code.</summary>
    private Dictionary<string, double> ExpectedHopGrams(Func<JsonElement, bool> include)
    {
        // The migration seeds these hop spellings into groups, so the oracle folds them too.
        var seeds = new Dictionary<string, string>
        {
            ["fuggles"] = "fuggle", ["styrian golding"] = "styrian goldings", ["savinja golding"] = "styrian goldings",
            ["hersbrucker"] = "hallertauer hersbrucker", ["amarillo gr vgxp01"] = "amarillo", ["columbus tomahawk zeus"] = "columbus", ["ctz"] = "columbus",
        };
        var totals = new Dictionary<string, double>();
        foreach (var node in Stub.Batches)
        {
            var batch = JsonDocument.Parse(node!.ToJsonString()).RootElement;
            if (!include(batch)) continue;
            foreach (var list in new[] { "batchHops", "batchHopsLocal" })
            {
                foreach (var hop in batch.GetProperty(list).EnumerateArray())
                {
                    var name = Annotation().Replace(hop.GetProperty("name").GetString()!, "").Trim().ToLowerInvariant();
                    name = seeds.GetValueOrDefault(name, name);
                    totals[name] = totals.GetValueOrDefault(name) + hop.GetProperty("amount").GetDouble();
                }
            }
        }
        return totals;
    }

    /// <summary>A name as the oracle sees it, so a row shown under its original spelling matches.</summary>
    private static string Folded(string name) => Annotation().Replace(name, "").Trim().ToLowerInvariant();

    private static bool Counted(JsonElement batch) => Str(batch, "status") != "Planning";

    // ---- Sync to usage rows to report ------------------------------------------------------------------------------

    [Fact]
    public async Task A_sync_derives_the_usage_and_the_report_counts_only_batches_from_Brewing_onwards()
    {
        await SyncAsync();

        var report = await ReportAsync();
        report.GetProperty("batches").GetInt32().ShouldBe(3);   // Planning is left out
        report.GetProperty("years").EnumerateArray().Select(y => y.GetInt32()).ShouldNotBeEmpty();
        Rows(report, "hop").EnumerateArray().Select(r => Str(r, "name")).ShouldNotContain("Cascade");   // only in the Planning batch

        await using var db = Factory.NewDb();
        (await db.IngredientUsage.Select(u => u.BatchId).Distinct().OrderBy(x => x).ToListAsync()).ShouldBe(["id-0001", "id-0030", "id-0050", "id-0064"]);
    }

    [Fact]
    public async Task The_report_equals_an_independent_calculation_over_the_same_fixtures()
    {
        await SyncAsync();

        var expected = ExpectedHopGrams(Counted);
        var actual = Rows(await ReportAsync(), "hop").EnumerateArray().ToDictionary(r => Folded(Str(r, "name")), Grams);

        actual.Keys.OrderBy(x => x).ShouldBe(expected.Keys.OrderBy(x => x));
        foreach (var (name, grams) in expected) actual[name].ShouldBe(grams, 0.001, name);
    }

    [Fact]
    public async Task The_malts_are_summed_in_grams_from_kilograms()
    {
        await SyncAsync();

        var expectedKg = Stub.Batches.Where(b => Str(JsonDocument.Parse(b!.ToJsonString()).RootElement, "status") != "Planning")
            .SelectMany(b => b!["batchFermentables"]!.AsArray().Concat(b["batchFermentablesLocal"]!.AsArray()))
            .Where(f => f!["name"]!.GetValue<string>() == "Gladfield Ale Malt").Sum(f => f!["amount"]!.GetValue<double>());

        Grams(Row(await ReportAsync(), "malt", "Gladfield Ale Malt")).ShouldBe(expectedKg * 1000, 0.001);
    }

    [Fact]
    public async Task A_year_report_holds_only_that_years_batches_and_an_empty_year_is_empty()
    {
        await SyncAsync();
        var years = (await ReportAsync()).GetProperty("years").EnumerateArray().Select(y => y.GetInt32()).ToList();
        var year = years[0];

        var report = await ReportAsync(year);
        report.GetProperty("year").GetInt32().ShouldBe(year);
        report.GetProperty("batches").GetInt32().ShouldBeGreaterThan(0);

        var empty = await ReportAsync(1999);
        empty.GetProperty("batches").GetInt32().ShouldBe(0);
        foreach (var category in new[] { "malt", "hop", "yeast", "adjunct", "style" }) Rows(empty, category).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task A_change_to_a_batch_upstream_is_picked_up_by_the_next_sync()
    {
        await SyncAsync();
        var before = Grams(Row(await ReportAsync(), "hop", "Mosaic"));

        Stub.Touch(FermentingId, b => b["batchHops"]!.AsArray().First(h => h!["name"]!.GetValue<string>() == "Mosaic")!["amount"] = 250);
        await SyncAsync();

        Grams(Row(await ReportAsync(), "hop", "Mosaic")).ShouldBe(before - 100 + 250, 0.001);
    }

    [Fact]
    public async Task A_batch_removed_upstream_leaves_the_report()
    {
        await SyncAsync();
        Stub.Batches.Remove(Stub.Batch(FermentingId));

        await SyncAsync();

        Rows(await ReportAsync(), "hop").EnumerateArray().Select(r => Str(r, "name")).ShouldNotContain("Mosaic");
        await using var db = Factory.NewDb();
        (await db.IngredientUsage.AnyAsync(u => u.BatchId == FermentingId)).ShouldBeFalse();
    }

    [Fact]
    public async Task Rederiving_rebuilds_the_usage_from_the_stored_snapshots_without_calling_Brewfather()
    {
        await SyncAsync();
        var expected = Rows(await ReportAsync(), "hop").GetRawText();
        await using (var db = Factory.NewDb()) await db.IngredientUsage.ExecuteDeleteAsync();   // as if a rule had changed and the rows were stale

        var reply = await PostAsync("/api/ingredients/rederive");

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Body.GetProperty("batches").GetInt32().ShouldBe(4);
        Rows(await ReportAsync(), "hop").GetRawText().ShouldBe(expected);
    }

    [Fact]
    public async Task The_first_report_after_an_upgrade_derives_from_the_snapshots_already_held()
    {
        await SyncAsync();
        await using (var db = Factory.NewDb()) await db.IngredientUsage.ExecuteDeleteAsync();

        Rows(await ReportAsync(), "hop").GetArrayLength().ShouldBeGreaterThan(0);
    }

    // ---- Overrides apply (V4, V24) -------------------------------------------------------------------------------

    [Fact]
    public async Task An_override_of_the_style_and_of_the_brew_date_moves_the_batch_in_the_report()
    {
        await SyncAsync();
        (await SendAsync(HttpMethod.Put, "/api/overrides", new { entityType = "bf_batch", entityId = CompletedId, field = "styleName", value = "Juicy IPA" })).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(HttpMethod.Put, "/api/overrides", new { entityType = "bf_batch", entityId = CompletedId, field = "brewDate", value = "2019-06-01" })).Status.ShouldBe(HttpStatusCode.OK);

        var report = await ReportAsync();   // no sync in between

        Row(report, "style", "Juicy IPA").GetProperty("batches").GetInt32().ShouldBe(1);
        report.GetProperty("years").EnumerateArray().Select(y => y.GetInt32()).ShouldContain(2019);
        Row(await ReportAsync(2019), "style", "Juicy IPA").GetProperty("batches").GetInt32().ShouldBe(1);
        Rows(await ReportAsync(2026), "style").EnumerateArray().Select(r => Str(r, "name")).ShouldNotContain("Juicy IPA");
    }

    // ---- Groups and names: a change updates reports without a sync -----------------------------------------------

    [Fact]
    public async Task Assigning_two_names_to_one_group_combines_them_in_the_report_without_a_sync()
    {
        await SyncAsync();
        var before = await ReportAsync();
        var rakau = Grams(Row(before, "hop", "Rakau"));
        var nectaron = Grams(Row(before, "hop", "Nectaron"));

        var group = await AssignAsync("hop", "Nectaron");
        group.Status.ShouldBe(HttpStatusCode.OK, group.Body.GetRawText());
        (await AssignAsync("hop", "Rakau", group.Id)).Status.ShouldBe(HttpStatusCode.OK);

        var after = await ReportAsync();
        var merged = Row(after, "hop", "Nectaron");
        Grams(merged).ShouldBe(rakau + nectaron, 0.001);
        merged.GetProperty("assigned").GetBoolean().ShouldBeTrue();
        merged.GetProperty("variants").EnumerateArray().Select(v => v.GetString()).ShouldBe(["Nectaron", "Rakau"], ignoreOrder: true);
        Rows(after, "hop").EnumerateArray().Select(r => Str(r, "name")).ShouldNotContain("Rakau");
    }

    [Fact]
    public async Task The_needs_grouping_list_shrinks_as_names_are_assigned()
    {
        await SyncAsync();
        var before = await GetJsonAsync("/api/ingredients/needs-grouping");
        bool Has(JsonElement list, string name) => list.EnumerateArray().Any(n => Str(n, "category") == "hop" && Str(n, "name") == name);
        Has(before, "Mosaic").ShouldBeTrue();
        Has(before, "Fuggle").ShouldBeFalse();   // seeded into a group already

        (await AssignAsync("hop", "Mosaic")).Status.ShouldBe(HttpStatusCode.OK);

        var after = await GetJsonAsync("/api/ingredients/needs-grouping");
        Has(after, "Mosaic").ShouldBeFalse();
        after.GetArrayLength().ShouldBe(before.GetArrayLength() - 1);
    }

    [Fact]
    public async Task The_seeded_hop_groups_combine_the_spellings_the_spike_found()
    {
        await SyncAsync();

        // Columbus (Tomahawk) is in two counted batches and reads as the seeded Columbus group.
        var columbus = Row(await ReportAsync(), "hop", "Columbus");
        columbus.GetProperty("assigned").GetBoolean().ShouldBeTrue();
        columbus.GetProperty("batches").GetInt32().ShouldBe(2);
        Grams(columbus).ShouldBe(55, 0.001);
        (await GetJsonAsync("/api/ingredients/groups?category=hop")).EnumerateArray().Select(g => Str(g, "name")).ShouldContain("Fuggle");
    }

    [Fact]
    public async Task Merging_two_groups_moves_the_names_and_undo_puts_them_back()
    {
        await SyncAsync();
        var one = await AssignAsync("hop", "Rakau");
        var two = await AssignAsync("hop", "Nectaron");
        var rakau = Grams(Row(await ReportAsync(), "hop", "Rakau"));
        var nectaron = Grams(Row(await ReportAsync(), "hop", "Nectaron"));

        var merge = await PostAsync($"/api/ingredients/groups/{one.Id}/merge", new { targetId = two.Id });
        merge.Status.ShouldBe(HttpStatusCode.OK, merge.Body.GetRawText());
        merge.Data.GetProperty("aliases").GetArrayLength().ShouldBe(2);
        Grams(Row(await ReportAsync(), "hop", "Nectaron")).ShouldBe(rakau + nectaron, 0.001);
        (await GetJsonAsync("/api/ingredients/groups?category=hop")).EnumerateArray().Select(g => g.GetProperty("id").GetGuid()).ShouldNotContain(one.Id);

        (await UndoAsync(merge.CommandId)).Status.ShouldBe(HttpStatusCode.OK);

        var restored = await ReportAsync();
        Grams(Row(restored, "hop", "Rakau")).ShouldBe(rakau, 0.001);
        Grams(Row(restored, "hop", "Nectaron")).ShouldBe(nectaron, 0.001);
    }

    [Fact]
    public async Task Merging_across_categories_or_into_itself_is_refused()
    {
        var hop = await AssignAsync("hop", "Rakau");
        var malt = await AssignAsync("malt", "Wheat Flaked");

        (await PostAsync($"/api/ingredients/groups/{hop.Id}/merge", new { targetId = malt.Id })).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await PostAsync($"/api/ingredients/groups/{hop.Id}/merge", new { targetId = hop.Id })).Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_group_name_is_unique_within_its_category_and_a_group_with_names_cannot_be_deleted()
    {
        var group = await AssignAsync("hop", "Rakau");

        var clash = await PostAsync("/api/ingredients/groups", new { category = "hop", name = "rakau" });
        clash.Status.ShouldBe(HttpStatusCode.Conflict);
        clash.Code.ShouldBe("GROUP_EXISTS");
        (await PostAsync("/api/ingredients/groups", new { category = "malt", name = "rakau" })).Status.ShouldBe(HttpStatusCode.Created);

        var delete = await SendAsync(HttpMethod.Delete, $"/api/ingredients/groups/{group.Id}?version={group.Version}");
        delete.Status.ShouldBe(HttpStatusCode.Conflict);
        delete.Code.ShouldBe("GROUP_HAS_NAMES");
    }

    [Fact]
    public async Task Renaming_and_unassigning_change_the_report_and_are_undoable()
    {
        await SyncAsync();
        var group = await AssignAsync("hop", "Rakau");
        var rename = await SendAsync(HttpMethod.Put, $"/api/ingredients/groups/{group.Id}", new { name = "Rakau NZ", version = group.Version });
        rename.Status.ShouldBe(HttpStatusCode.OK, rename.Body.GetRawText());
        Row(await ReportAsync(), "hop", "Rakau NZ").GetProperty("assigned").GetBoolean().ShouldBeTrue();

        var aliasId = rename.Data.GetProperty("aliases")[0].GetProperty("id").GetGuid();
        var unassign = await SendAsync(HttpMethod.Delete, $"/api/ingredients/aliases/{aliasId}");
        unassign.Status.ShouldBe(HttpStatusCode.OK);
        Row(await ReportAsync(), "hop", "Rakau").GetProperty("assigned").GetBoolean().ShouldBeFalse();

        (await UndoAsync(unassign.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        Row(await ReportAsync(), "hop", "Rakau NZ").GetProperty("assigned").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task A_stale_version_is_a_conflict()
    {
        var group = await AssignAsync("hop", "Rakau");
        (await SendAsync(HttpMethod.Put, $"/api/ingredients/groups/{group.Id}", new { name = "One", version = group.Version })).Status.ShouldBe(HttpStatusCode.OK);

        var stale = await SendAsync(HttpMethod.Put, $"/api/ingredients/groups/{group.Id}", new { name = "Two", version = group.Version });

        stale.Status.ShouldBe(HttpStatusCode.Conflict);
        stale.Code.ShouldBe("CONCURRENCY_CONFLICT");
    }

    [Fact]
    public async Task A_bad_category_or_name_is_a_validation_error()
    {
        (await AssignAsync("beer", "X")).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await AssignAsync("hop", "  ")).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await PostAsync("/api/ingredients/groups", new { category = "hop", name = new string('x', 121) })).Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---- Explainable down to the batch line --------------------------------------------------------------------

    [Fact]
    public async Task Every_total_can_be_traced_to_the_batch_lines_that_make_it_up()
    {
        await SyncAsync();
        var report = await ReportAsync();
        foreach (var row in Rows(report, "hop").EnumerateArray())
        {
            var lines = await GetJsonAsync($"/api/ingredients/lines?category=hop&ref={Uri.EscapeDataString(Str(row, "ref"))}");
            lines.EnumerateArray().Sum(l => l.GetProperty("amount").GetDouble()).ShouldBe(Grams(row), 0.001, Str(row, "name"));
            lines.EnumerateArray().Select(l => Str(l, "batchId")).Distinct().Count().ShouldBe(row.GetProperty("batches").GetInt32());
        }
    }

    [Fact]
    public async Task The_lines_of_a_style_are_its_batches_and_a_year_narrows_them()
    {
        await SyncAsync();
        var row = Row(await ReportAsync(), "style", "Hazy IPA (New England / NEIPA)");

        var lines = await GetJsonAsync($"/api/ingredients/lines?category=style&ref={Uri.EscapeDataString(Str(row, "ref"))}");
        lines.GetArrayLength().ShouldBe(1);
        Str(lines[0], "batchId").ShouldBe(CompletedId);
        (await GetJsonAsync($"/api/ingredients/lines?category=style&ref={Uri.EscapeDataString(Str(row, "ref"))}&year=1999")).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task A_line_keeps_the_inventory_item_and_the_amount_exactly_as_Brewfather_has_it()
    {
        await SyncAsync();
        var row = Row(await ReportAsync(), "malt", "Gladfield Pilsner Malt");

        var line = (await GetJsonAsync($"/api/ingredients/lines?category=malt&ref={Uri.EscapeDataString(Str(row, "ref"))}")).EnumerateArray().First();

        Str(line, "unit").ShouldBe("g");
        Str(line, "sourceUnit").ShouldBe("kg");
        line.GetProperty("amount").GetDouble().ShouldBe(line.GetProperty("sourceAmount").GetDouble() * 1000, 0.001);
        line.GetProperty("inventoryId").GetString().ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task An_unknown_category_for_lines_is_a_validation_error() =>
        (await Client.GetAsync("/api/ingredients/lines?category=beer&ref=k:x")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

    // ---- Chart data (D7) ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Chart_data_has_the_styles_by_batches_and_the_hops_by_grams()
    {
        await SyncAsync();

        var charts = await GetJsonAsync("/api/ingredients/charts");

        var styles = charts.GetProperty("styles").EnumerateArray().ToList();
        styles.Sum(s => s.GetProperty("value").GetDouble()).ShouldBe(3);
        var hops = charts.GetProperty("hops").EnumerateArray().ToDictionary(s => Folded(Str(s, "name")), s => s.GetProperty("value").GetDouble());
        var expected = ExpectedHopGrams(Counted);
        hops.Keys.OrderBy(x => x).ShouldBe(expected.Keys.OrderBy(x => x));
        hops.Values.ShouldBe(hops.Values.OrderByDescending(v => v));   // largest slice first
    }

    // ---- Export ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_groups_and_names_are_exported_and_the_usage_rows_are_not()
    {
        await SyncAsync();
        (await AssignAsync("hop", "Rakau")).Status.ShouldBe(HttpStatusCode.OK);

        var document = await GetJsonAsync("/api/export");

        document.GetProperty("format_version").GetInt32().ShouldBe(3);
        var data = document.GetProperty("data");
        data.GetProperty("ingredient_group").EnumerateArray().Select(g => Str(g, "name")).ShouldContain("Rakau");
        data.GetProperty("ingredient_alias").EnumerateArray().Select(a => Str(a, "key")).ShouldContain("rakau");
        data.TryGetProperty("ingredient_usage", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task A_version_2_file_imports_with_no_groups_and_the_report_still_works()
    {
        await SyncAsync();
        var document = System.Text.Json.Nodes.JsonNode.Parse((await GetJsonAsync("/api/export")).GetRawText())!.AsObject();
        document["format_version"] = 2;
        document["data"]!.AsObject().Remove("ingredient_group");
        document["data"]!.AsObject().Remove("ingredient_alias");

        var preview = await Client.PostAsync("/api/import/preview", new StringContent(document.ToJsonString(), System.Text.Encoding.UTF8, "application/json"));
        preview.StatusCode.ShouldBe(HttpStatusCode.OK);
        var token = JsonDocument.Parse(await preview.Content.ReadAsStringAsync()).RootElement.GetProperty("previewToken").GetString();
        (await Client.PostAsJsonAsync("/api/import", new { previewToken = token, confirmReplace = true })).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await GetJsonAsync("/api/ingredients/groups")).GetArrayLength().ShouldBe(0);
        Rows(await ReportAsync(), "hop").EnumerateArray().ShouldAllBe(r => !r.GetProperty("assigned").GetBoolean());
    }
}
