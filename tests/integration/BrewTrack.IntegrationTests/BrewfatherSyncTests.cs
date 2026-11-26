using System.Net;
using System.Text.Json;
using BrewTrack.Api.Integrations;
using BrewTrack.IntegrationTests.Infrastructure;
using BrewTrack.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace BrewTrack.IntegrationTests;

/// <summary>Sync end to end into PostgreSQL, from the fixture-replaying stub. The real Brewfather is never called.</summary>
[Collection(PostgresCollection.Name)]
public class BrewfatherSyncTests(PostgresFixture postgres) : BrewApiTestBase(postgres)
{
    private BrewfatherStub Stub => Factory.Stub;

    private const string FermentingId = "id-0050";
    private const string ConditioningId = "id-0030";
    private const string CompletedId = "id-0001";

    /// <summary>Runs a sync and waits for it. Returns the refresh result.</summary>
    private async Task<JsonElement> SyncAsync()
    {
        var reply = await PostAsync("/api/integrations/brewfather/refresh?wait=true");
        reply.Status.ShouldBe(HttpStatusCode.OK, reply.Body.GetRawText());
        return reply.Body;
    }

    private async Task<JsonElement> ProviderAsync() =>
        (await GetJsonAsync("/api/status")).GetProperty("providers").EnumerateArray().Single(p => Str(p, "id") == "brewfather");

    // ---- Paging and the calendar's view of a batch -----------------------------------------------------------------

    [Fact]
    public async Task The_batch_list_can_be_read_a_page_at_a_time_newest_first()
    {
        await SyncAsync();

        var all = (await GetJsonAsync("/api/brewfather/batches")).EnumerateArray().Select(b => Str(b, "id")).ToList();
        all.Count.ShouldBe(4);
        var first = (await GetJsonAsync("/api/brewfather/batches?limit=3&offset=0")).EnumerateArray().Select(b => Str(b, "id")).ToList();
        var next = (await GetJsonAsync("/api/brewfather/batches?limit=3&offset=3")).EnumerateArray().Select(b => Str(b, "id")).ToList();

        first.ShouldBe(all.Take(3));
        next.ShouldBe(all.Skip(3));
        (await GetJsonAsync("/api/brewfather/batches?limit=3&offset=10")).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task A_brew_on_the_calendar_carries_the_status_of_its_linked_batch()
    {
        await SyncAsync();
        var fermenter = await CreateFermenterAsync();
        var linked = await CreateBrewAsync("Linked", fermenter.Id, "2026-11-16", 3);
        await SendAsync(HttpMethod.Put, $"/api/brews/{linked.Id}", new { name = "Linked", colour = "#E9A23B", fermenterId = fermenter.Id, startWeek = "2026-11-16", durationWeeks = 3, version = linked.Version, bfBatchId = FermentingId });
        await CreateBrewAsync("Plain", fermenter.Id, "2026-11-23", 2);

        var brews = (await CalendarAsync("2026-11-09", "2026-12-14")).GetProperty("brews").EnumerateArray().ToList();

        Str(brews.Single(b => Str(b, "name") == "Linked"), "bfBatchStatus").ShouldBe("Fermenting");
        brews.Single(b => Str(b, "name") == "Plain").GetProperty("bfBatchStatus").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    // ---- A first sync ------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_first_sync_fills_the_cache_and_the_provider_is_healthy()
    {
        var result = await SyncAsync();

        result.GetProperty("started").GetBoolean().ShouldBeTrue();
        await using var db = Factory.NewDb();
        (await db.BfBatches.OrderBy(b => b.BatchNo).Select(b => b.Status).ToListAsync()).ShouldBe(["Completed", "Conditioning", "Fermenting", "Planning"]);
        (await db.BfRecipes.CountAsync()).ShouldBe(2);
        (await db.BfInventory.CountAsync()).ShouldBe(12);   // three of each of four kinds
        (await db.BfRawSnapshots.CountAsync()).ShouldBe(6);   // four batches and two recipes
        (await db.BfReadings.Select(r => r.BatchId).OrderBy(x => x).ToListAsync()).ShouldBe([ConditioningId, FermentingId]);

        var provider = await ProviderAsync();
        Str(provider, "state").ShouldBe("healthy");
        provider.GetProperty("lastSuccessAt").GetDateTimeOffset().ShouldBe(Clock.UtcNow);
        provider.GetProperty("lastError").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task The_cache_holds_the_normalised_fields_and_the_merged_ingredients()
    {
        await SyncAsync();

        var batch = (await GetJsonAsync($"/api/brewfather/batches/{CompletedId}")).GetProperty("batch");
        Str(batch, "status").ShouldBe("Completed");
        batch.GetProperty("batchNo").GetInt32().ShouldBe(154);
        Str(batch, "styleName").ShouldNotBeNullOrEmpty();
        var detail = await GetJsonAsync($"/api/brewfather/batches/{CompletedId}");
        var citra = detail.GetProperty("ingredients").EnumerateArray().Single(i => Str(i, "name") == "Citra");
        Str(citra, "unit").ShouldBe("g");
        citra.GetProperty("amount").GetDouble().ShouldBe(100);
        citra.GetProperty("recipeAmount").GetDouble().ShouldBe(100);
    }

    [Fact]
    public async Task The_brew_date_is_in_the_configured_time_zone_and_follows_a_change_of_zone()
    {
        await SyncAsync();
        (await GetJsonAsync($"/api/brewfather/batches/{CompletedId}")).GetProperty("batch").GetProperty("brewDate").GetString().ShouldBe("2026-02-05");

        await ChangeSettingAsync("time.zone", "Australia/Sydney");
        await SyncAsync();

        (await GetJsonAsync($"/api/brewfather/batches/{CompletedId}")).GetProperty("batch").GetProperty("brewDate").GetString().ShouldBe("2026-02-06");
    }

    // ---- Change detection --------------------------------------------------------------------------------------

    [Fact]
    public async Task A_second_sync_with_nothing_changed_writes_nothing()
    {
        await SyncAsync();
        await using var before = Factory.NewDb();
        var batchStamps = await before.BfBatches.ToDictionaryAsync(b => b.Id, b => b.SyncedAt);
        var recipeStamps = await before.BfRecipes.ToDictionaryAsync(r => r.Id, r => r.SyncedAt);
        var readingStamps = await before.BfReadings.ToDictionaryAsync(r => r.BatchId, r => r.FetchedAt);
        Clock.Advance(TimeSpan.FromHours(3));

        await SyncAsync();

        await using var after = Factory.NewDb();
        (await after.BfBatches.ToDictionaryAsync(b => b.Id, b => b.SyncedAt)).ShouldBe(batchStamps);
        (await after.BfRecipes.ToDictionaryAsync(r => r.Id, r => r.SyncedAt)).ShouldBe(recipeStamps);
        var readings = await after.BfReadings.ToDictionaryAsync(r => r.BatchId, r => r.FetchedAt);
        readings[FermentingId].ShouldBeGreaterThan(readingStamps[FermentingId]);   // fermenting readings are fetched every sync
        readings[ConditioningId].ShouldBe(readingStamps[ConditioningId]);          // conditioning ones about daily
        (await ProviderAsync()).GetProperty("lastSuccessAt").GetDateTimeOffset().ShouldBe(Clock.UtcNow);
    }

    [Fact]
    public async Task A_changed_revision_updates_only_that_batch()
    {
        await SyncAsync();
        await using var before = Factory.NewDb();
        var stamps = await before.BfBatches.ToDictionaryAsync(b => b.Id, b => b.SyncedAt);
        Clock.Advance(TimeSpan.FromHours(3));
        Stub.Touch(FermentingId, b => b["recipe"]!["name"] = "Renamed Upstream");

        await SyncAsync();

        await using var after = Factory.NewDb();
        var batches = await after.BfBatches.ToDictionaryAsync(b => b.Id);
        batches[FermentingId].Name.ShouldBe("Renamed Upstream");
        batches[FermentingId].SyncedAt.ShouldBe(Clock.UtcNow);
        foreach (var id in batches.Keys.Where(k => k != FermentingId)) batches[id].SyncedAt.ShouldBe(stamps[id]);
        (await after.BfRawSnapshots.SingleAsync(r => r.EntityId == FermentingId)).Raw.ShouldContain("Renamed Upstream");
    }

    [Fact]
    public async Task Conditioning_readings_are_fetched_again_after_a_day()
    {
        await SyncAsync();
        Stub.Requests.Clear();
        Clock.Advance(TimeSpan.FromHours(25));

        await SyncAsync();

        Stub.Requests.ShouldContain($"/v2/batches/{ConditioningId}/readings");
        Stub.Requests.ShouldContain($"/v2/batches/{FermentingId}/readings");
        Stub.Requests.ShouldNotContain($"/v2/batches/{CompletedId}/readings");   // a completed batch is never polled
    }

    [Fact]
    public async Task A_sync_makes_the_calls_the_budget_expects()
    {
        await SyncAsync();

        // 1 page of batches, 1 of recipes, 4 inventory lists, and readings for the fermenting and the conditioning batch.
        Stub.Requests.Count.ShouldBe(1 + 1 + 4 + 2);
        Stub.Requests.ShouldAllBe(r => !r.Contains("readings/last"));
    }

    [Fact]
    public async Task A_batch_removed_from_brewfather_leaves_the_cache_but_not_a_brew_linked_to_it()
    {
        await SyncAsync();
        var brew = await CreateBrewAsync("Linked");
        (await SendAsync(HttpMethod.Put, $"/api/brews/{brew.Id}", new { name = "Linked", colour = brew.Data.GetProperty("colour").GetString(), version = brew.Version, bfBatchId = CompletedId })).Status.ShouldBe(HttpStatusCode.OK);
        Stub.Batches.Remove(Stub.Batch(CompletedId));

        await SyncAsync();

        await using var db = Factory.NewDb();
        (await db.BfBatches.AnyAsync(b => b.Id == CompletedId)).ShouldBeFalse();
        (await db.BfRawSnapshots.AnyAsync(r => r.EntityId == CompletedId)).ShouldBeFalse();
        (await BrewAsync(brew.Id)).GetProperty("bfBatchId").GetString().ShouldBe(CompletedId);   // the brew keeps its tag
    }

    [Fact]
    public async Task Many_batches_are_read_across_pages()
    {
        Stub.AddBatchClones(116);

        await SyncAsync();

        await using var db = Factory.NewDb();
        (await db.BfBatches.CountAsync()).ShouldBe(120);
        Stub.Requests.Count(r => r.StartsWith("/v2/batches?")).ShouldBe(3);
    }

    // ---- Failure -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_failing_sync_leaves_the_old_cache_intact_and_sets_the_health_with_a_message_that_has_no_key_in_it()
    {
        await SyncAsync();
        Stub.Touch(FermentingId, b => b["recipe"]!["name"] = "Should Not Arrive");
        Stub.FailAll = () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        Clock.Advance(TimeSpan.FromHours(3));

        await SyncAsync();

        var provider = await ProviderAsync();
        Str(provider, "state").ShouldBe("degraded");
        Str(provider, "lastError").ShouldBe("Brewfather answered 503.");
        provider.GetProperty("lastSuccessAt").GetDateTimeOffset().ShouldBe(Clock.UtcNow.AddHours(-3));
        await using var db = Factory.NewDb();
        (await db.BfBatches.CountAsync()).ShouldBe(4);
        (await db.BfBatches.SingleAsync(b => b.Id == FermentingId)).Name.ShouldNotBe("Should Not Arrive");
    }

    [Fact]
    public async Task A_sync_that_fails_part_way_writes_none_of_what_it_had_already_read()
    {
        await SyncAsync();
        Stub.Touch(CompletedId, b => b["recipe"]!["name"] = "Half Way");
        Stub.Recipes.RemoveAt(0);
        Stub.FailAfterCalls = 2;   // the batches and the recipes are read, then the first inventory call fails
        Clock.Advance(TimeSpan.FromHours(3));

        await SyncAsync();

        Str(await ProviderAsync(), "state").ShouldBe("degraded");
        await using var db = Factory.NewDb();
        (await db.BfBatches.SingleAsync(b => b.Id == CompletedId)).Name.ShouldNotBe("Half Way");
        (await db.BfRecipes.CountAsync()).ShouldBe(2);
    }

    [Fact]
    public async Task Three_failures_in_a_row_make_it_down_and_the_next_success_clears_it()
    {
        await SyncAsync();
        Stub.FailAll = () => new HttpResponseMessage(HttpStatusCode.BadGateway);

        for (var i = 0; i < 3; i++) await SyncAsync();

        Str(await ProviderAsync(), "state").ShouldBe("down");
        Stub.FailAll = null;
        await SyncAsync();
        var provider = await ProviderAsync();
        Str(provider, "state").ShouldBe("healthy");
        provider.GetProperty("lastError").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Rejected_credentials_are_down_at_once_with_a_message_that_does_not_hold_the_key()
    {
        await SyncAsync();
        Stub.FailAll = () => new HttpResponseMessage(HttpStatusCode.Unauthorized);

        await SyncAsync();

        var provider = await ProviderAsync();
        Str(provider, "state").ShouldBe("down");
        Str(provider, "lastError").ShouldContain("refused the key");
        provider.GetRawText().ShouldNotContain(BrewfatherStub.ApiKey);
    }

    [Fact]
    public async Task A_provider_that_has_never_worked_is_down_after_its_first_failure_and_the_screens_still_read_an_empty_cache()
    {
        Stub.FailAll = () => new HttpResponseMessage(HttpStatusCode.InternalServerError);

        await SyncAsync();

        Str(await ProviderAsync(), "state").ShouldBe("down");
        (await GetJsonAsync("/api/brewfather/batches")).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task A_429_is_waited_out_and_the_next_sync_inside_the_wait_makes_no_call()
    {
        await SyncAsync();
        Clock.Advance(TimeSpan.FromHours(3));
        Stub.RateLimitNext(retryAfterSeconds: 300);
        await SyncAsync();
        Str(await ProviderAsync(), "state").ShouldBe("degraded");
        var calls = Stub.Requests.Count;

        await SyncAsync();   // still inside the five minutes

        Stub.Requests.Count.ShouldBe(calls);
        Str(await ProviderAsync(), "lastError").ShouldContain("wait");

        Clock.Advance(TimeSpan.FromSeconds(301));
        await SyncAsync();
        Str(await ProviderAsync(), "state").ShouldBe("healthy");
    }

    [Fact]
    public async Task The_hour_ceiling_stops_a_sync_that_would_not_fit_and_it_is_not_counted_as_a_failure()
    {
        await SyncAsync();
        var limiter = Factory.Services.GetRequiredService<RollingHourLimiter>();
        while (limiter.Remaining > 3) limiter.TryRecord();
        var calls = Stub.Requests.Count;
        Clock.Advance(TimeSpan.FromMinutes(10));

        await SyncAsync();

        Stub.Requests.Count.ShouldBe(calls);   // nothing was called
        var provider = await ProviderAsync();
        Str(provider, "state").ShouldBe("healthy");
        Str(provider, "lastError").ShouldContain("calls are left this hour");
    }

    // ---- One at a time and the schedule -----------------------------------------------------------------------

    [Fact]
    public async Task Refreshes_requested_together_run_one_sync()
    {
        Stub.Delay = TimeSpan.FromMilliseconds(150);

        var replies = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => PostAsync("/api/integrations/brewfather/refresh?wait=true")));

        replies.Count(r => r.Body.GetProperty("started").GetBoolean()).ShouldBe(1);
        replies.Count(r => r.Body.GetProperty("alreadyRunning").GetBoolean()).ShouldBe(4);
        Stub.Requests.Count.ShouldBe(1 + 1 + 4 + 2);   // one sync's worth
    }

    [Fact]
    public async Task Refresh_without_waiting_answers_at_once_and_the_sync_finishes_in_the_background()
    {
        Stub.Delay = TimeSpan.FromMilliseconds(100);

        var reply = await PostAsync("/api/integrations/brewfather/refresh");

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Body.GetProperty("started").GetBoolean().ShouldBeTrue();
        reply.Body.GetProperty("provider").GetProperty("syncing").GetBoolean().ShouldBeTrue();
        for (var i = 0; i < 100 && Str(await ProviderAsync(), "state") != "healthy"; i++) await Task.Delay(100);
        Str(await ProviderAsync(), "state").ShouldBe("healthy");
        (await GetJsonAsync("/api/brewfather/batches")).GetArrayLength().ShouldBe(4);
    }

    [Fact]
    public async Task The_scheduler_syncs_when_due_by_the_interval_setting_and_a_manual_refresh_counts()
    {
        var scheduler = Factory.Services.GetRequiredService<SyncScheduler>();

        await scheduler.RunDueAsync(default);   // never synced, so due
        Stub.Requests.Count.ShouldBeGreaterThan(0);
        var calls = Stub.Requests.Count;

        Clock.Advance(TimeSpan.FromMinutes(179));
        await scheduler.RunDueAsync(default);
        Stub.Requests.Count.ShouldBe(calls);   // 3 hours not yet up

        Clock.Advance(TimeSpan.FromMinutes(1));
        await scheduler.RunDueAsync(default);
        Stub.Requests.Count.ShouldBeGreaterThan(calls);   // now it is

        calls = Stub.Requests.Count;
        await ChangeSettingAsync("sync.interval_minutes", 30);
        Clock.Advance(TimeSpan.FromMinutes(31));
        await SyncAsync();   // a manual refresh restarts the interval
        calls = Stub.Requests.Count;
        Clock.Advance(TimeSpan.FromMinutes(29));
        await scheduler.RunDueAsync(default);
        Stub.Requests.Count.ShouldBe(calls);
        Clock.Advance(TimeSpan.FromMinutes(1));
        await scheduler.RunDueAsync(default);
        Stub.Requests.Count.ShouldBeGreaterThan(calls);
    }

    // ---- Secrets -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_brewfather_key_never_appears_in_a_response_or_a_log()
    {
        await SyncAsync();
        Stub.FailAll = () => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        await SyncAsync();   // a failure path as well as a success path
        var brew = await CreateBrewAsync("Linked");

        var urls = new[]
        {
            "/api/status", "/api/settings", "/api/brewfather/batches", $"/api/brewfather/batches/{FermentingId}", "/api/brewfather/recipes",
            "/api/brewfather/inventory", "/api/overrides", "/api/history", "/api/export", "/api/openapi.json", $"/api/brews/{brew.Id}",
        };
        foreach (var url in urls)
        {
            var text = await Client.GetStringAsync(url);
            text.ShouldNotContain(BrewfatherStub.ApiKey, customMessage: url);
            text.ShouldNotContain(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{BrewfatherStub.UserId}:{BrewfatherStub.ApiKey}")), customMessage: url);
        }
        Factory.Logs.All.ShouldNotContain(BrewfatherStub.ApiKey);
        Factory.Logs.All.ShouldNotContain("Basic ");
        Factory.Logs.All.ShouldContain("brewfather sync failed");   // the failure was logged, just without the key in it
    }

    [Fact]
    public async Task The_cache_is_not_part_of_the_export()
    {
        await SyncAsync();

        var export = JsonDocument.Parse(await Client.GetStringAsync("/api/export")).RootElement.GetProperty("data");

        export.TryGetProperty("override", out _).ShouldBeTrue();
        foreach (var table in new[] { "bf_batch", "bf_recipe", "bf_raw_snapshot", "bf_inventory_item", "bf_reading", "provider_health" })
            export.TryGetProperty(table, out _).ShouldBeFalse(table);
    }
}

/// <summary>An installation with no Brewfather key.</summary>
[Collection(PostgresCollection.Name)]
public class BrewfatherNotConfiguredTests(PostgresFixture postgres) : BrewApiTestBase(postgres)
{
    protected override bool BrewfatherConfigured => false;

    [Fact]
    public async Task Without_a_key_the_provider_is_unconfigured_and_a_refresh_calls_nothing()
    {
        var provider = (await GetJsonAsync("/api/status")).GetProperty("providers").EnumerateArray().Single();
        Str(provider, "state").ShouldBe("unconfigured");

        var refresh = await PostAsync("/api/integrations/brewfather/refresh?wait=true");

        refresh.Status.ShouldBe(HttpStatusCode.OK);
        refresh.Body.GetProperty("started").GetBoolean().ShouldBeFalse();
        Factory.Stub.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_unknown_integration_is_a_404()
    {
        (await PostAsync("/api/integrations/nonesuch/refresh")).Status.ShouldBe(HttpStatusCode.NotFound);
    }
}

/// <summary>A tiny hourly ceiling.</summary>
[Collection(PostgresCollection.Name)]
public class BrewfatherBudgetTests(PostgresFixture postgres) : BrewApiTestBase(postgres)
{
    protected override int BrewfatherMaxCallsPerHour => 5;

    [Fact]
    public async Task A_sync_that_needs_more_calls_than_the_ceiling_allows_is_not_started()
    {
        var reply = await PostAsync("/api/integrations/brewfather/refresh?wait=true");

        reply.Status.ShouldBe(HttpStatusCode.OK);
        Factory.Stub.Requests.ShouldBeEmpty();
        var provider = (await GetJsonAsync("/api/status")).GetProperty("providers").EnumerateArray().Single();
        Str(provider, "lastError").ShouldContain("needs about");
    }
}
