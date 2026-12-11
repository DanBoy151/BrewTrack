using System.Net;
using System.Text.Json;
using BrewTrack.IntegrationTests.Infrastructure;
using BrewTrack.TestSupport;
using Shouldly;

namespace BrewTrack.IntegrationTests;

/// <summary>
/// The order planner end to end: a sync from the Brewfather stand-in, brews on the calendar linked to its recipes and batches, and the
/// comparison with its inventory. The clock is fixed in the week of 2026-11-16 and the real Brewfather is never called.
/// </summary>
[Collection(PostgresCollection.Name)]
public class PlanningApiTests(PostgresFixture postgres) : BrewApiTestBase(postgres)
{
    private BrewfatherStub Stub => Factory.Stub;

    private const string LagerRecipe = "id-0074";     // Saphir 20 g and 40 g
    private const string CompletedBatch = "id-0001";
    private const string PlanningBatch = "id-0064";

    private async Task SyncAsync() =>
        (await PostAsync("/api/integrations/brewfather/refresh?wait=true")).Status.ShouldBe(HttpStatusCode.OK);

    private async Task<Guid> LinkedBrewAsync(string name, string? start = null, string? recipe = null, string? batch = null, decimal? volume = null)
    {
        var fermenter = start is null ? (Guid?)null : (await CreateFermenterAsync($"F {name}")).Id;
        var reply = await PostAsync("/api/brews", new
        {
            name, fermenterId = fermenter, startWeek = start, durationWeeks = start is null ? (int?)null : 2,
            bfRecipeId = recipe, bfBatchId = batch, volumeL = volume,
        });
        reply.Status.ShouldBe(HttpStatusCode.Created);
        return reply.Id;
    }

    private async Task<List<JsonElement>> BrewsAsync() => (await GetJsonAsync("/api/planning/brews")).GetProperty("brews").EnumerateArray().ToList();

    private async Task<JsonElement> RequirementsAsync(params Guid[] ids) =>
        await GetJsonAsync("/api/planning/requirements?" + string.Join('&', ids.Select(id => $"brewId={id}")));

    private static JsonElement Row(JsonElement requirements, string category, string name) =>
        requirements.GetProperty("rows").EnumerateArray().Single(r => Str(r, "category") == category && Str(r, "name") == name);

    private static double Number(JsonElement e, string name) => e.GetProperty(name).GetDouble();

    [Fact]
    public async Task Brews_still_to_be_brewed_are_listed_with_where_their_ingredients_come_from()
    {
        await SyncAsync();
        await LinkedBrewAsync("Lager", "2026-12-07", recipe: LagerRecipe, volume: 99);
        await LinkedBrewAsync("Planned batch", batch: PlanningBatch);
        await LinkedBrewAsync("No recipe", "2026-12-07");
        await LinkedBrewAsync("Already brewed", "2026-12-07", batch: CompletedBatch);
        await LinkedBrewAsync("In the past", "2026-10-05", recipe: LagerRecipe);

        var brews = await BrewsAsync();

        brews.Select(b => Str(b, "name")).ShouldBe(["Lager", "No recipe", "Planned batch"]);   // week order, unscheduled last
        Str(brews[0], "source").ShouldBe("recipe");
        brews[0].GetProperty("volumeDiffers").GetBoolean().ShouldBeTrue();
        brews[1].GetProperty("source").ValueKind.ShouldBe(JsonValueKind.Null);
        Str(brews[1], "problem").ShouldBe("No recipe is linked.");
        Str(brews[2], "source").ShouldBe("batch");
    }

    [Fact]
    public async Task The_selected_brews_are_compared_with_the_inventory()
    {
        await SyncAsync();
        var one = await LinkedBrewAsync("Lager one", "2026-12-07", recipe: LagerRecipe);
        var two = await LinkedBrewAsync("Lager two", "2027-01-04", recipe: LagerRecipe);

        var result = await RequirementsAsync(one, two);

        var saphir = Row(result, "hop", "Saphir");
        Number(saphir, "required").ShouldBe(120);
        Str(saphir, "unit").ShouldBe("g");
        Str(saphir, "status").ShouldBe("unmatched");   // not in the fixture inventory
        Str(saphir, "orderBy").ShouldBe("2026-11-23");   // two weeks before the first brew that needs it
        saphir.GetProperty("uses").GetArrayLength().ShouldBe(2);
        result.GetProperty("stock").EnumerateArray().Select(s => Str(s, "name")).ShouldContain("Cascade");
    }

    [Fact]
    public async Task Matching_an_ingredient_to_a_stock_name_gives_the_difference_and_the_week_it_runs_short()
    {
        await SyncAsync();
        var one = await LinkedBrewAsync("Lager one", "2026-12-07", recipe: LagerRecipe);
        var two = await LinkedBrewAsync("Lager two", "2027-01-04", recipe: LagerRecipe);
        var three = await LinkedBrewAsync("Lager three", "2027-02-01", recipe: LagerRecipe);

        // Pride of Ringwood has 155 g in the fixtures: enough for two brews of 60 g, not three.
        var group = (await PostAsync("/api/ingredients/aliases", new { category = "hop", name = "Pride of Ringwood" })).Id;
        (await PostAsync("/api/ingredients/aliases", new { category = "hop", name = "Saphir", groupId = group })).Status.ShouldBe(HttpStatusCode.OK);

        var row = Row(await RequirementsAsync(one, two, three), "hop", "Pride of Ringwood");

        Number(row, "held").ShouldBe(155);
        Number(row, "difference").ShouldBe(-25);
        Str(row, "status").ShouldBe("short");
        Str(row, "shortFromWeek").ShouldBe("2027-02-01");
        Str(row, "orderBy").ShouldBe("2027-01-18");
    }

    [Fact]
    public async Task The_lead_time_setting_moves_the_order_by_date()
    {
        await SyncAsync();
        var brew = await LinkedBrewAsync("Lager", "2027-01-04", recipe: LagerRecipe);
        await ChangeSettingAsync("planning.order_lead_weeks", 5);

        Str(Row(await RequirementsAsync(brew), "hop", "Saphir"), "orderBy").ShouldBe("2026-11-30");
    }

    [Fact]
    public async Task A_planned_batch_needs_only_what_has_not_already_been_taken_from_stock()
    {
        await SyncAsync();
        Stub.Touch(PlanningBatch, b =>
        {
            var citra = b["batchHops"]!.AsArray().First(h => h!["name"]!.GetValue<string>() == "Centennial")!;
            citra["removedAmount"] = 100;
        });
        await SyncAsync();
        var brew = await LinkedBrewAsync("Planned batch", batch: PlanningBatch);

        var row = Row(await RequirementsAsync(brew), "hop", "Centennial");

        Number(row, "required").ShouldBe(50);
        Number(row.GetProperty("uses")[0], "deducted").ShouldBe(100);
    }

    [Fact]
    public async Task Nothing_selected_or_a_brew_that_cannot_be_planned_gives_no_rows()
    {
        await SyncAsync();
        var unlinked = await LinkedBrewAsync("No recipe");

        (await GetJsonAsync("/api/planning/requirements")).GetProperty("rows").GetArrayLength().ShouldBe(0);
        (await RequirementsAsync(unlinked, Guid.NewGuid())).GetProperty("rows").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task The_sync_asks_for_complete_inventory_so_units_are_included()
    {
        await SyncAsync();

        Stub.Requests.Where(r => r.StartsWith("/v2/inventory/")).ShouldAllBe(r => r.Contains("complete=true"));
    }
}
