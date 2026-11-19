using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BrewTrack.Api.Brews;
using BrewTrack.IntegrationTests.Infrastructure;
using BrewTrack.TestSupport;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Shouldly;

namespace BrewTrack.IntegrationTests;

/// <summary>Reading the Brewfather copy, overrides and drift, and linking brews to batches and recipes.</summary>
[Collection(PostgresCollection.Name)]
public class BrewfatherOverlayTests(PostgresFixture postgres) : KegApiTestBase(postgres)
{
    private BrewfatherStub Stub => Factory.Stub;

    private const string FermentingId = "id-0050";
    private const string CompletedId = "id-0001";
    private const string PlanningId = "id-0064";

    private async Task SyncAsync() =>
        (await PostAsync("/api/integrations/brewfather/refresh?wait=true")).Status.ShouldBe(HttpStatusCode.OK);

    private Task<Reply> OverrideAsync(string entityId, string field, string value, string entityType = "bf_batch") =>
        SendAsync(HttpMethod.Put, "/api/overrides", new { entityType, entityId, field, value });

    private async Task<JsonElement> BatchAsync(string id) => (await GetJsonAsync($"/api/brewfather/batches/{id}")).GetProperty("batch");

    // ---- Reading the copy --------------------------------------------------------------------------------------

    [Fact]
    public async Task Batches_are_listed_newest_first_and_filtered_by_status_text_and_whether_they_are_linked()
    {
        await SyncAsync();

        (await GetJsonAsync("/api/brewfather/batches")).EnumerateArray().Select(b => b.GetProperty("batchNo").GetInt32()).ShouldBe([182, 181, 157, 154]);
        (await GetJsonAsync("/api/brewfather/batches?status=Fermenting")).EnumerateArray().Select(b => Str(b, "id")).ShouldBe([FermentingId]);
        (await GetJsonAsync("/api/brewfather/batches?q=%23181")).EnumerateArray().Select(b => Str(b, "id")).ShouldBe([FermentingId]);

        var brew = await CreateBrewAsync("Linked");
        await SendAsync(HttpMethod.Put, $"/api/brews/{brew.Id}", new { name = "Linked", colour = "#E9A23B", version = brew.Version, bfBatchId = CompletedId });
        (await GetJsonAsync("/api/brewfather/batches?linked=true")).EnumerateArray().Select(b => Str(b, "id")).ShouldBe([CompletedId]);
        (await GetJsonAsync("/api/brewfather/batches?linked=false")).GetArrayLength().ShouldBe(3);
        Str((await GetJsonAsync("/api/brewfather/batches?linked=true"))[0], "brewName").ShouldBe("Linked");
    }

    [Fact]
    public async Task Hidden_and_archived_batches_are_stored_as_flags_and_left_out_unless_asked_for()
    {
        Stub.Touch(CompletedId, b => b["hidden"] = true);
        Stub.Touch(PlanningId, b => b["_archived"] = true);
        await SyncAsync();

        (await GetJsonAsync("/api/brewfather/batches")).GetArrayLength().ShouldBe(2);
        var all = await GetJsonAsync("/api/brewfather/batches?includeHidden=true");
        all.GetArrayLength().ShouldBe(4);
        all.EnumerateArray().Single(b => Str(b, "id") == CompletedId).GetProperty("hidden").GetBoolean().ShouldBeTrue();
        all.EnumerateArray().Single(b => Str(b, "id") == PlanningId).GetProperty("archived").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task A_batch_detail_has_its_ingredients_and_its_readings_oldest_first_with_when_they_were_fetched()
    {
        await SyncAsync();

        var detail = await GetJsonAsync($"/api/brewfather/batches/{FermentingId}");

        var readings = detail.GetProperty("readings");
        readings.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("sg").GetDouble()).ShouldBe([1.042, 1.012]);
        readings.GetProperty("fetchedAt").GetDateTimeOffset().ShouldBe(Clock.UtcNow);
        detail.GetProperty("ingredients").GetArrayLength().ShouldBeGreaterThan(5);
        (await GetJsonAsync($"/api/brewfather/batches/{CompletedId}")).GetProperty("readings").ValueKind.ShouldBe(JsonValueKind.Null);   // completed batches are never polled
        (await Client.GetAsync("/api/brewfather/batches/no-such")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Recipes_and_inventory_are_read_from_the_cache()
    {
        await SyncAsync();

        var recipes = await GetJsonAsync("/api/brewfather/recipes");
        recipes.GetArrayLength().ShouldBe(2);
        var id = Str(recipes[0], "id");
        (await GetJsonAsync($"/api/brewfather/recipes/{id}")).GetProperty("ingredients").GetArrayLength().ShouldBeGreaterThan(0);
        (await GetJsonAsync($"/api/brewfather/recipes?q={Uri.EscapeDataString(Str(recipes[0], "name"))}")).GetArrayLength().ShouldBeGreaterThan(0);
        (await GetJsonAsync("/api/brewfather/inventory?type=hops")).EnumerateArray().ShouldAllBe(i => Str(i, "unit") == "g");
        (await GetJsonAsync("/api/brewfather/inventory")).GetArrayLength().ShouldBe(12);
        (await Client.GetAsync("/api/brewfather/recipes/no-such")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_copy_is_readable_while_brewfather_is_down()
    {
        await SyncAsync();
        Stub.FailAll = () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        Clock.Advance(TimeSpan.FromHours(3));
        await SyncAsync();

        (await GetJsonAsync("/api/brewfather/batches")).GetArrayLength().ShouldBe(4);
        (await GetJsonAsync("/api/brewfather/recipes")).GetArrayLength().ShouldBe(2);
    }

    // ---- Overrides ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task An_override_reads_before_upstream_and_both_values_are_shown()
    {
        await SyncAsync();
        var upstream = Str(await BatchAsync(FermentingId), "name");

        var set = await OverrideAsync(FermentingId, "name", "House Pale Ale");

        set.Status.ShouldBe(HttpStatusCode.OK, set.Body.GetRawText());
        Str(set.Data, "upstreamValue").ShouldBe(upstream);
        (await AuditOfAsync(set.CommandId)).ShouldBe([("override", "create")]);
        var batch = await BatchAsync(FermentingId);
        Str(batch, "name").ShouldBe("House Pale Ale");
        Str(batch.GetProperty("upstream"), "name").ShouldBe(upstream);
        batch.GetProperty("overrides").GetArrayLength().ShouldBe(1);
        batch.GetProperty("hasDrift").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Setting_the_same_field_again_changes_the_override_and_keeps_the_baseline()
    {
        await SyncAsync();
        var first = await OverrideAsync(FermentingId, "name", "One");

        var second = await OverrideAsync(FermentingId, "name", "Two");

        second.Id.ShouldBe(first.Id);
        Str(second.Data, "value").ShouldBe("Two");
        Str(second.Data, "upstreamValue").ShouldBe(Str(first.Data, "upstreamValue"));
        (await AuditOfAsync(second.CommandId)).ShouldBe([("override", "update")]);
        (await GetJsonAsync("/api/overrides")).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task The_brew_date_style_and_recipe_fields_can_be_overridden_and_nothing_else()
    {
        await SyncAsync();
        var recipeId = Str((await GetJsonAsync("/api/brewfather/recipes"))[0], "id");

        (await OverrideAsync(CompletedId, "brewDate", "2026-02-07")).Status.ShouldBe(HttpStatusCode.OK);
        (await OverrideAsync(CompletedId, "styleName", "House Lager")).Status.ShouldBe(HttpStatusCode.OK);
        (await OverrideAsync(recipeId, "name", "My Recipe", "bf_recipe")).Status.ShouldBe(HttpStatusCode.OK);

        var batch = await BatchAsync(CompletedId);
        Str(batch, "brewDate").ShouldBe("2026-02-07");
        Str(batch, "styleName").ShouldBe("House Lager");
        Str((await GetJsonAsync("/api/brewfather/recipes"))[0], "name").ShouldBe("My Recipe");

        var status = await OverrideAsync(CompletedId, "status", "Completed");
        status.Status.ShouldBe(HttpStatusCode.BadRequest);
        status.Body.GetProperty("errors").TryGetProperty("field", out _).ShouldBeTrue();
        (await OverrideAsync(CompletedId, "brewDate", "next week")).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await OverrideAsync(CompletedId, "name", "  ")).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await OverrideAsync(CompletedId, "brewDate", "2026-02-07", "keg")).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await OverrideAsync("no-such", "name", "x")).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Clearing_an_override_goes_back_to_what_brewfather_says_and_undo_brings_it_back()
    {
        await SyncAsync();
        var set = await OverrideAsync(FermentingId, "name", "Mine");

        var clear = await SendAsync(HttpMethod.Delete, $"/api/overrides/{set.Id}?version={set.Version}");

        clear.Status.ShouldBe(HttpStatusCode.OK);
        (await AuditOfAsync(clear.CommandId)).ShouldBe([("override", "delete")]);
        Str(await BatchAsync(FermentingId), "name").ShouldNotBe("Mine");
        (await GetJsonAsync("/api/overrides")).GetArrayLength().ShouldBe(0);

        (await UndoAsync(clear.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        Str(await BatchAsync(FermentingId), "name").ShouldBe("Mine");
    }

    [Fact]
    public async Task Undoing_an_override_removes_it_and_redoing_puts_it_back()
    {
        await SyncAsync();
        var set = await OverrideAsync(FermentingId, "name", "Mine");

        var undo = await UndoAsync(set.CommandId);
        undo.Status.ShouldBe(HttpStatusCode.OK);
        (await GetJsonAsync("/api/overrides")).GetArrayLength().ShouldBe(0);

        (await UndoAsync(undo.CommandId)).Status.ShouldBe(HttpStatusCode.OK);   // redo
        Str(await BatchAsync(FermentingId), "name").ShouldBe("Mine");
    }

    [Fact]
    public async Task A_stale_version_is_a_conflict_that_changes_nothing()
    {
        await SyncAsync();
        var set = await OverrideAsync(FermentingId, "name", "One");
        await OverrideAsync(FermentingId, "name", "Two");

        var clear = await SendAsync(HttpMethod.Delete, $"/api/overrides/{set.Id}?version={set.Version}");

        clear.Status.ShouldBe(HttpStatusCode.Conflict);
        clear.Code.ShouldBe("CONCURRENCY_CONFLICT");
        (await GetJsonAsync("/api/overrides")).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task The_history_describes_overrides_in_plain_words()
    {
        await SyncAsync();
        var set = await OverrideAsync(FermentingId, "name", "House Pale");
        await SendAsync(HttpMethod.Delete, $"/api/overrides/{set.Id}?version={set.Version}");

        var summaries = (await GetJsonAsync("/api/history")).GetProperty("items").EnumerateArray().Select(i => Str(i, "summary")).ToList();

        summaries.ShouldBe(["Went back to Brewfather's name", "Set name to House Pale, over Brewfather's"]);
    }

    // ---- Drift -------------------------------------------------------------------------------------------------

    private async Task<Reply> DriftedAsync()
    {
        await SyncAsync();
        var set = await OverrideAsync(FermentingId, "name", "Mine");
        Clock.Advance(TimeSpan.FromHours(3));
        Stub.Touch(FermentingId, b => b["recipe"]!["name"] = "Changed Upstream");
        await SyncAsync();
        return set;
    }

    [Fact]
    public async Task When_brewfather_changes_an_overridden_field_it_is_flagged_and_nothing_is_applied()
    {
        await DriftedAsync();

        var batch = await BatchAsync(FermentingId);

        Str(batch, "name").ShouldBe("Mine");   // the user's value still wins
        batch.GetProperty("hasDrift").GetBoolean().ShouldBeTrue();
        Str(batch.GetProperty("upstream"), "name").ShouldBe("Changed Upstream");
        var flagged = await GetJsonAsync("/api/overrides?drifted=true");
        flagged.GetArrayLength().ShouldBe(1);
        Str(flagged[0], "driftValue").ShouldBe("Changed Upstream");
    }

    [Fact]
    public async Task Keeping_the_users_value_clears_the_drift_and_does_not_flag_it_again_on_the_next_sync()
    {
        var set = await DriftedAsync();
        var current = (await GetJsonAsync("/api/overrides"))[0];

        var keep = await PostAsync($"/api/overrides/{set.Id}/keep", new { version = Str(current, "version") });

        keep.Status.ShouldBe(HttpStatusCode.OK, keep.Body.GetRawText());
        Str(keep.Data, "value").ShouldBe("Mine");
        Str(keep.Data, "upstreamValue").ShouldBe("Changed Upstream");
        keep.Data.GetProperty("driftValue").ValueKind.ShouldBe(JsonValueKind.Null);
        Clock.Advance(TimeSpan.FromHours(3));
        await SyncAsync();
        (await BatchAsync(FermentingId)).GetProperty("hasDrift").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Accepting_the_new_value_is_clearing_the_override()
    {
        var set = await DriftedAsync();
        var current = (await GetJsonAsync("/api/overrides"))[0];

        (await SendAsync(HttpMethod.Delete, $"/api/overrides/{set.Id}?version={Str(current, "version")}")).Status.ShouldBe(HttpStatusCode.OK);

        var batch = await BatchAsync(FermentingId);
        Str(batch, "name").ShouldBe("Changed Upstream");
        batch.GetProperty("hasDrift").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Each_field_is_resolved_on_its_own()
    {
        await SyncAsync();
        var name = await OverrideAsync(FermentingId, "name", "My name");
        var style = await OverrideAsync(FermentingId, "styleName", "My style");
        Clock.Advance(TimeSpan.FromHours(3));
        Stub.Touch(FermentingId, b =>
        {
            b["recipe"]!["name"] = "New upstream name";
            b["recipe"]!["style"]!["name"] = "New upstream style";
        });
        await SyncAsync();
        var versions = (await GetJsonAsync("/api/overrides")).EnumerateArray().ToDictionary(o => Str(o, "field"), o => Str(o, "version"));

        (await PostAsync($"/api/overrides/{name.Id}/keep", new { version = versions["name"] })).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(HttpMethod.Delete, $"/api/overrides/{style.Id}?version={versions["styleName"]}")).Status.ShouldBe(HttpStatusCode.OK);

        var batch = await BatchAsync(FermentingId);
        Str(batch, "name").ShouldBe("My name");
        Str(batch, "styleName").ShouldBe("New upstream style");
        batch.GetProperty("hasDrift").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Keeping_when_there_is_no_drift_is_refused()
    {
        await SyncAsync();
        var set = await OverrideAsync(FermentingId, "name", "Mine");

        var keep = await PostAsync($"/api/overrides/{set.Id}/keep", new { version = set.Version });

        keep.Status.ShouldBe(HttpStatusCode.Conflict);
        keep.Code.ShouldBe("NO_DRIFT");
    }

    [Fact]
    public async Task When_upstream_changes_back_or_comes_to_agree_the_drift_goes_away_by_itself()
    {
        await SyncAsync();
        var original = Str(await BatchAsync(FermentingId), "name");
        await OverrideAsync(FermentingId, "name", "Mine");
        Clock.Advance(TimeSpan.FromHours(3));
        Stub.Touch(FermentingId, b => b["recipe"]!["name"] = "Elsewhere");
        await SyncAsync();
        (await BatchAsync(FermentingId)).GetProperty("hasDrift").GetBoolean().ShouldBeTrue();

        Clock.Advance(TimeSpan.FromHours(3));
        Stub.Touch(FermentingId, b => b["recipe"]!["name"] = original);   // back to what it was
        await SyncAsync();

        (await BatchAsync(FermentingId)).GetProperty("hasDrift").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Overrides_are_in_the_export_and_come_back_with_an_import_drift_included()
    {
        await DriftedAsync();
        var export = JsonNode.Parse(await Client.GetStringAsync("/api/export"))!.AsObject();
        export["data"]!["override"]!.AsArray().Count.ShouldBe(1);
        export["data"]!["override"]![0]!["drift_value"]!.GetValue<string>().ShouldBe("Changed Upstream");

        var preview = await Client.PostAsync("/api/import/preview", new StringContent(export.ToJsonString(), Encoding.UTF8, "application/json"));
        preview.StatusCode.ShouldBe(HttpStatusCode.OK, await preview.Content.ReadAsStringAsync());
        var token = (await ReadAsync(preview)).GetProperty("previewToken").GetString()!;
        (await Client.PostAsync("/api/import", new StringContent(JsonSerializer.Serialize(new { previewToken = token, confirmReplace = true }), Encoding.UTF8, "application/json"))).StatusCode.ShouldBe(HttpStatusCode.OK);

        var again = JsonNode.Parse(await Client.GetStringAsync("/api/export"))!.AsObject();
        export.Remove("exported_at");
        again.Remove("exported_at");
        again["data"]!["override"]!.ToJsonString().ShouldBe(export["data"]!["override"]!.ToJsonString());
        Str(await BatchAsync(FermentingId), "name").ShouldBe("Mine");   // the cache survived and the override still reads over it
    }

    // ---- Linking brews to batches and recipes ------------------------------------------------------------------

    [Fact]
    public async Task A_brew_can_be_tagged_with_a_cached_batch_and_recipe_and_untagged_again()
    {
        await SyncAsync();
        var recipeId = Str((await GetJsonAsync("/api/brewfather/recipes"))[0], "id");
        var brew = await CreateBrewAsync("Planned");

        var tag = await SendAsync(HttpMethod.Put, $"/api/brews/{brew.Id}", new { name = "Planned", colour = "#E9A23B", version = brew.Version, bfBatchId = FermentingId, bfRecipeId = recipeId });

        tag.Status.ShouldBe(HttpStatusCode.OK, tag.Body.GetRawText());
        Str(tag.Data, "bfBatchId").ShouldBe(FermentingId);
        Str(tag.Data, "bfRecipeId").ShouldBe(recipeId);
        Str(tag.Data, "source").ShouldBe("planned");
        Str(await BatchAsync(FermentingId), "brewName").ShouldBe("Planned");

        var untag = await SendAsync(HttpMethod.Put, $"/api/brews/{brew.Id}", new { name = "Planned", colour = "#E9A23B", version = tag.Version });
        untag.Data.GetProperty("bfBatchId").ValueKind.ShouldBe(JsonValueKind.Null);
        (await BatchAsync(FermentingId)).GetProperty("brewId").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task A_brew_can_be_created_already_tagged()
    {
        await SyncAsync();

        var brew = await PostAsync("/api/brews", new { name = "Tagged", bfBatchId = FermentingId });

        brew.Status.ShouldBe(HttpStatusCode.Created, brew.Body.GetRawText());
        Str(brew.Data, "bfBatchId").ShouldBe(FermentingId);
    }

    [Fact]
    public async Task A_tag_that_is_not_in_the_cache_is_refused_and_says_to_refresh()
    {
        await SyncAsync();
        var brew = await CreateBrewAsync("Planned");

        var reply = await SendAsync(HttpMethod.Put, $"/api/brews/{brew.Id}", new { name = "Planned", colour = "#E9A23B", version = brew.Version, bfBatchId = "never-heard-of-it" });

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        reply.Body.GetProperty("errors").GetProperty("bfBatchId")[0].GetString()!.ShouldContain("Refresh");
        (await BrewAsync(brew.Id)).GetProperty("bfBatchId").ValueKind.ShouldBe(JsonValueKind.Null);
        (await PostAsync("/api/brews", new { name = "X", bfRecipeId = "nope" })).Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_batch_belongs_to_one_brew_but_a_deleted_brew_lets_go_of_it()
    {
        await SyncAsync();
        var first = await PostAsync("/api/brews", new { name = "First", bfBatchId = FermentingId });

        var second = await PostAsync("/api/brews", new { name = "Second", bfBatchId = FermentingId });

        second.Status.ShouldBe(HttpStatusCode.Conflict);
        second.Code.ShouldBe("BATCH_ALREADY_LINKED");
        second.Body.GetProperty("detail").GetString()!.ShouldContain("First");

        await SendAsync(HttpMethod.Delete, $"/api/brews/{first.Id}?version={first.Version}");
        (await PostAsync("/api/brews", new { name = "Second", bfBatchId = FermentingId })).Status.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task The_database_itself_refuses_two_live_brews_on_one_batch()
    {
        await using var db = Factory.NewDb();
        var now = DateTimeOffset.UtcNow;
        BrewRow Brew(string name) => new() { Id = Guid.CreateVersion7(), Name = name, Colour = "#E9A23B", BfBatchId = "id-0050", CreatedAt = now, UpdatedAt = now };
        db.Brews.Add(Brew("One"));
        await db.SaveChangesAsync();

        await using var other = Factory.NewDb();
        other.Brews.Add(Brew("Two"));
        var ex = await Should.ThrowAsync<DbUpdateException>(() => other.SaveChangesAsync());
        ((PostgresException)ex.InnerException!).SqlState.ShouldBe("23505");

        await using var deleted = Factory.NewDb();
        var third = Brew("Three");
        third.DeletedAt = now;
        deleted.Brews.Add(third);
        await deleted.SaveChangesAsync();   // a deleted brew does not count
    }

    [Fact]
    public async Task A_brew_can_be_made_from_a_batch_with_its_name_style_and_size_and_asking_again_returns_the_same_brew()
    {
        await SyncAsync();

        var made = await PostAsync($"/api/brewfather/batches/{FermentingId}/brew");

        made.Status.ShouldBe(HttpStatusCode.OK, made.Body.GetRawText());
        Str(made.Data, "source").ShouldBe("from_batch");
        Str(made.Data, "bfBatchId").ShouldBe(FermentingId);
        made.Data.GetProperty("fermenterId").ValueKind.ShouldBe(JsonValueKind.Null);
        Str(made.Data, "name").ShouldBe(Str(await BatchAsync(FermentingId), "name"));
        made.Data.GetProperty("volumeL").GetDecimal().ShouldBeGreaterThan(0);
        (await AuditOfAsync(made.CommandId)).ShouldBe([("brew", "create")]);

        var again = await PostAsync($"/api/brewfather/batches/{FermentingId}/brew");
        again.Id.ShouldBe(made.Id);
        (await AuditOfAsync(again.CommandId)).ShouldBeEmpty();
        (await GetJsonAsync("/api/brews")).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task A_brew_made_from_a_batch_uses_the_overridden_name_and_can_be_undone()
    {
        await SyncAsync();
        await OverrideAsync(FermentingId, "name", "House Pale");

        var made = await PostAsync($"/api/brewfather/batches/{FermentingId}/brew");

        Str(made.Data, "name").ShouldBe("House Pale");
        (await UndoAsync(made.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        (await BatchAsync(FermentingId)).GetProperty("brewId").ValueKind.ShouldBe(JsonValueKind.Null);
        (await PostAsync("/api/brewfather/batches/no-such/brew")).Status.ShouldBe(HttpStatusCode.NotFound);
    }
}
