using System.Net;
using System.Text.Json;
using Shouldly;

namespace BrewTrack.IntegrationTests.Infrastructure;

/// <summary>Helpers for the keg and tap endpoints. The clock is fixed at Wednesday 2026-11-18 (the week of Monday 2026-11-16).</summary>
public abstract class KegApiTestBase(PostgresFixture postgres) : BrewApiTestBase(postgres)
{
    protected async Task<Reply> CreateKegAsync(string name = "Keg 01", decimal volumeL = 19, string type = "corny ball-lock")
    {
        var reply = await PostAsync("/api/kegs", new { name, volumeL, type });
        reply.Status.ShouldBe(HttpStatusCode.Created, reply.Body.GetRawText());
        return reply;
    }

    protected Task<Reply> CreateFillRawAsync(
        Guid kegId, string? label = "House Pale", Guid? brewId = null, decimal volumeL = 19, string filledWeek = "2026-11-16",
        string? expectedEmptyWeek = null, string? status = null) =>
        PostAsync("/api/keg-fills", new { kegId, brewId, label, volumeL, filledWeek, expectedEmptyWeek, status });

    protected async Task<Reply> CreateFillAsync(
        Guid kegId, string? label = "House Pale", Guid? brewId = null, decimal volumeL = 19, string filledWeek = "2026-11-16",
        string? expectedEmptyWeek = null, string? status = null)
    {
        var reply = await CreateFillRawAsync(kegId, label, brewId, volumeL, filledWeek, expectedEmptyWeek, status);
        reply.Status.ShouldBe(HttpStatusCode.Created, reply.Body.GetRawText());
        return reply;
    }

    protected async Task<Reply> LoanAsync(Guid kegId, string borrower = "Sam", string dateOut = "2026-11-10", string expectedReturn = "2026-12-01")
    {
        var reply = await PostAsync($"/api/kegs/{kegId}/loans", new { borrower, dateOut, expectedReturn });
        reply.Status.ShouldBe(HttpStatusCode.Created, reply.Body.GetRawText());
        return reply;
    }

    protected async Task<Reply> CreateLocationAsync(string name = "Kitchen")
    {
        var reply = await PostAsync("/api/tap-locations", new { name });
        reply.Status.ShouldBe(HttpStatusCode.Created, reply.Body.GetRawText());
        return reply;
    }

    protected async Task<Reply> CreateTypeAsync(string name = "Nitro")
    {
        var reply = await PostAsync("/api/tap-types", new { name });
        reply.Status.ShouldBe(HttpStatusCode.Created, reply.Body.GetRawText());
        return reply;
    }

    /// <summary>The id of a seeded tap type, by name.</summary>
    protected async Task<Guid> TypeIdAsync(string name = "Normal")
    {
        var types = await GetJsonAsync("/api/tap-types");
        return types.EnumerateArray().First(t => Str(t, "name") == name).GetProperty("id").GetGuid();
    }

    protected async Task<Reply> CreateTapAsync(string name, Guid locationId, Guid? typeId = null)
    {
        var reply = await PostAsync("/api/taps", new { name, locationId, typeId = typeId ?? await TypeIdAsync() });
        reply.Status.ShouldBe(HttpStatusCode.Created, reply.Body.GetRawText());
        return reply;
    }

    /// <summary>A location with one tap in it, the usual starting point.</summary>
    protected async Task<(Reply Location, Reply Tap)> OneTapAsync(string tap = "Tap 1", string location = "Kitchen")
    {
        var l = await CreateLocationAsync(location);
        return (l, await CreateTapAsync(tap, l.Id));
    }

    protected Task<Reply> AssignAsync(Guid tapId, Guid fillId, bool? moveFromTap = null, bool? replace = null, DateTimeOffset? at = null) =>
        PostAsync($"/api/taps/{tapId}/assign", new { kegFillId = fillId, moveFromTap, replace, at });

    protected Task<Reply> QueueAddAsync(Guid tapId, Guid brewId, Guid? kegFillId = null, int? position = null, string? indicativeDate = null) =>
        PostAsync($"/api/taps/{tapId}/queue", new { brewId, kegFillId, position, indicativeDate });

    protected async Task<JsonElement> GridAsync(string from = "2026-11-09", int weeks = 8, bool includeRetired = false) =>
        await GetJsonAsync($"/api/keg-grid?from={from}&weeks={weeks}&includeRetired={(includeRetired ? "true" : "false")}");

    protected async Task<JsonElement> BoardAsync(bool includeRetired = false) =>
        await GetJsonAsync($"/api/tap-board?includeRetired={(includeRetired ? "true" : "false")}");

    protected async Task<JsonElement> QueueAsync(Guid tapId) => await GetJsonAsync($"/api/taps/{tapId}/queue");

    protected async Task<JsonElement> KegAsync(Guid id) => await GetJsonAsync($"/api/kegs/{id}");

    protected async Task<JsonElement> FillAsync(Guid id) => await GetJsonAsync($"/api/keg-fills/{id}");

    protected static JsonElement Row(JsonElement grid, string kegName) =>
        grid.GetProperty("rows").EnumerateArray().First(r => r.GetProperty("keg").GetProperty("name").GetString() == kegName);

    protected static string[] States(JsonElement row) =>
        row.GetProperty("cells").EnumerateArray().Select(c => c.GetProperty("state").GetString()!).ToArray();

    protected static JsonElement BoardTap(JsonElement board, string tapName) =>
        board.GetProperty("locations").EnumerateArray().SelectMany(l => l.GetProperty("taps").EnumerateArray())
            .First(t => t.GetProperty("tap").GetProperty("name").GetString() == tapName);

    /// <summary>The audit rows a command wrote, as (entity type, action) pairs in the order they were written.</summary>
    protected async Task<(string Entity, string Action)[]> AuditOfAsync(Guid commandId)
    {
        await using var db = Factory.NewDb();
        var rows = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            db.AuditLog.Where(x => x.CommandId == commandId).OrderBy(x => x.Id));
        return rows.Select(r => (r.EntityType, r.Action)).ToArray();
    }
}
