using System.Net;
using System.Net.Http.Json;
using BrewTrack.IntegrationTests.Infrastructure;
using Shouldly;

namespace BrewTrack.IntegrationTests;

[Collection(PostgresCollection.Name)]
public class StatusAndSettingsApiTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    [Fact]
    public async Task Health_answers_ok_when_the_database_is_reachable()
    {
        var response = await Client.GetAsync("/health");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadAsync(response)).GetProperty("status").GetString().ShouldBe("ok");
    }

    [Fact]
    public async Task Status_reports_version_server_time_and_brewfather_as_not_yet_synced()
    {
        var status = await GetJsonAsync("/api/status");

        status.GetProperty("appVersion").GetString().ShouldNotBeNullOrWhiteSpace();
        status.GetProperty("serverTime").GetDateTimeOffset().ShouldBe(Clock.UtcNow);
        var provider = status.GetProperty("providers").EnumerateArray().Single();
        provider.GetProperty("id").GetString().ShouldBe("brewfather");
        provider.GetProperty("state").GetString().ShouldBe("unknown");   // configured, but never synced
        provider.GetProperty("syncing").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task An_unknown_route_is_a_404()
    {
        (await Client.GetAsync("/api/nope")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Patching_a_setting_returns_the_envelope_and_persists_the_change()
    {
        var ok = await PatchSettingsAsync(new Dictionary<string, object> { ["units.system"] = "imperial", ["sync.interval_minutes"] = 60 });

        ok.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadAsync(ok);
        body.GetProperty("commandId").GetGuid().ShouldNotBe(Guid.Empty);
        body.GetProperty("warnings").GetArrayLength().ShouldBe(0);
        body.GetProperty("data").GetProperty("units.system").GetString().ShouldBe("imperial");
        body.GetProperty("data").GetProperty("sync.interval_minutes").GetInt32().ShouldBe(60);

        var settings = await GetJsonAsync("/api/settings");
        settings.GetProperty("units.system").GetString().ShouldBe("imperial");
        settings.GetProperty("sync.interval_minutes").GetInt32().ShouldBe(60);
        settings.GetProperty("ui.theme").GetString().ShouldBe("system");   // untouched
    }

    [Fact]
    public async Task A_patch_writes_one_audit_row_per_changed_setting_sharing_the_command_id()
    {
        var commandId = Guid.NewGuid();

        await PatchSettingsAsync(new Dictionary<string, object> { ["units.system"] = "imperial", ["ui.theme"] = "dark" }, commandId);

        await using var db = Factory.NewDb();
        var rows = db.AuditLog.Where(x => x.CommandId == commandId).ToList();
        rows.Count.ShouldBe(2);
        rows.ShouldAllBe(r => r.Command == "PatchSettings" && r.EntityType == "setting" && r.Action == "update");
        rows.ShouldAllBe(r => r.At == Clock.UtcNow);
        rows.Select(r => r.Before).ShouldContain(b => b!.Contains("metric"));
    }

    [Fact]
    public async Task Setting_a_value_it_already_has_changes_nothing_and_writes_no_audit_row()
    {
        await PatchSettingsAsync(new Dictionary<string, object> { ["units.system"] = "metric" });

        await using var db = Factory.NewDb();
        db.AuditLog.Count().ShouldBe(0);
    }

    [Fact]
    public async Task An_invalid_value_is_a_400_problem_naming_the_field_and_changes_nothing()
    {
        var response = await PatchSettingsAsync(new Dictionary<string, object> { ["ui.theme"] = "blue", ["units.system"] = "imperial" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await ReadAsync(response);
        problem.GetProperty("code").GetString().ShouldBe("VALIDATION_FAILED");
        problem.GetProperty("errors").GetProperty("ui.theme")[0].GetString()!.ShouldContain("Must be one of");

        var settings = await GetJsonAsync("/api/settings");
        settings.GetProperty("units.system").GetString().ShouldBe("metric");   // the valid half was not applied either
    }

    [Fact]
    public async Task An_unknown_setting_is_rejected()
    {
        var response = await PatchSettingsAsync(new Dictionary<string, object> { ["made.up"] = 1 });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync(response)).GetProperty("errors").GetProperty("made.up")[0].GetString().ShouldBe("Unknown setting.");
    }

    [Fact]
    public async Task An_empty_patch_is_rejected()
    {
        var response = await PatchSettingsAsync(new Dictionary<string, object>());

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Sending_the_same_command_id_twice_applies_the_edit_once()
    {
        var commandId = Guid.NewGuid();
        (await PatchSettingsAsync(new Dictionary<string, object> { ["units.system"] = "imperial" }, commandId))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        var again = await PatchSettingsAsync(new Dictionary<string, object> { ["ui.theme"] = "dark" }, commandId);

        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ReadAsync(again)).GetProperty("code").GetString().ShouldBe("COMMAND_ALREADY_APPLIED");
        (await GetJsonAsync("/api/settings")).GetProperty("ui.theme").GetString().ShouldBe("system");
    }

    [Fact]
    public async Task A_malformed_body_is_a_400_with_the_standard_problem_shape()
    {
        var response = await Client.PatchAsync("/api/settings", new StringContent("{ not json", System.Text.Encoding.UTF8, "application/json"));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync(response)).GetProperty("code").GetString().ShouldBe("VALIDATION_FAILED");
    }

    [Fact]
    public async Task Unknown_properties_on_a_request_are_rejected_not_ignored()
    {
        var response = await Client.PostAsJsonAsync("/api/import",
            new { previewToken = "x", confirmReplace = true, extra = 1 });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync(response)).GetProperty("code").GetString().ShouldBe("VALIDATION_FAILED");
    }
}
