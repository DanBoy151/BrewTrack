using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Shouldly;

namespace BrewTrack.IntegrationTests.Infrastructure;

/// <summary>Helpers for the fermenter and brew endpoints. The clock is fixed at Wednesday 2026-11-18 (the week of Monday 2026-11-16).</summary>
public abstract class BrewApiTestBase(PostgresFixture postgres) : ApiTestBase(postgres)
{
    protected sealed record Reply(HttpStatusCode Status, JsonElement Body)
    {
        public JsonElement Data => Body.GetProperty("data");

        public Guid CommandId => Body.GetProperty("commandId").GetGuid();

        public Guid Id => Data.GetProperty("id").GetGuid();

        public string Version => Data.GetProperty("version").GetString()!;

        public string Code => Body.GetProperty("code").GetString()!;

        public IEnumerable<JsonElement> Warnings => Body.GetProperty("warnings").EnumerateArray();

        public IEnumerable<string> WarningCodes => Warnings.Select(w => w.GetProperty("code").GetString()!);
    }

    protected async Task<Reply> SendAsync(HttpMethod method, string url, object? body = null, Guid? commandId = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body);
        if (commandId is not null) request.Headers.Add("X-Command-Id", commandId.ToString());
        var response = await Client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return new Reply(response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    protected Task<Reply> PostAsync(string url, object? body = null, Guid? commandId = null) => SendAsync(HttpMethod.Post, url, body ?? new { }, commandId);

    protected async Task<Reply> CreateFermenterAsync(
        string name = "Bucket A", string type = "bucket", decimal capacityL = 25, bool pressure = false, bool temp = false)
    {
        var reply = await PostAsync("/api/fermenters", new { name, type, capacityL, pressureCapable = pressure, tempControlled = temp });
        reply.Status.ShouldBe(HttpStatusCode.Created);
        return reply;
    }

    protected async Task<Reply> CreateBrewAsync(
        string name = "Pale Ale", Guid? fermenterId = null, string? start = null, int? weeks = null, string? colour = null)
    {
        var reply = await PostAsync("/api/brews", new { name, colour, fermenterId, startWeek = start, durationWeeks = weeks });
        reply.Status.ShouldBe(HttpStatusCode.Created);
        return reply;
    }

    protected Task<Reply> MoveAsync(Reply brew, Guid fermenterId, string start) =>
        PostAsync($"/api/brews/{brew.Id}/move", new { fermenterId, startWeek = start, version = brew.Version });

    protected Task<Reply> UndoAsync(Guid commandId) => PostAsync($"/api/commands/{commandId}/undo");

    protected async Task<JsonElement> CalendarAsync(string from, string to, bool includeRetired = false) =>
        await GetJsonAsync($"/api/calendar?from={from}&to={to}&includeRetired={(includeRetired ? "true" : "false")}");

    protected async Task<JsonElement> BrewAsync(Guid id) => await GetJsonAsync($"/api/brews/{id}");

    protected async Task<JsonElement> FermenterAsync(Guid id) => await GetJsonAsync($"/api/fermenters/{id}");

    protected static string Str(JsonElement element, string name) => element.GetProperty(name).GetString()!;

    protected static JsonNode? Node(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? JsonNode.Parse(value.GetRawText()) : null;
}
