using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BrewTrack.IntegrationTests.Infrastructure;
using BrewTrack.TestSupport;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BrewTrack.IntegrationTests;

[Collection(PostgresCollection.Name)]
public class ExportImportApiTests(PostgresFixture fixture) : ApiTestBase(fixture)
{
    private async Task<JsonObject> ExportAsync(HttpClient? client = null)
    {
        var response = await (client ?? Client).GetAsync("/api/export");
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
    }

    private static StringContent Body(JsonNode document) =>
        new(document.ToJsonString(), Encoding.UTF8, "application/json");

    private async Task<HttpResponseMessage> PreviewAsync(JsonNode document, HttpClient? client = null) =>
        await (client ?? Client).PostAsync("/api/import/preview", Body(document));

    private async Task<HttpResponseMessage> ImportAsync(string token, bool confirm = true, HttpClient? client = null) =>
        await (client ?? Client).PostAsJsonAsync("/api/import", new { previewToken = token, confirmReplace = confirm });

    private async Task<string> PreviewTokenAsync(JsonNode document, HttpClient? client = null)
    {
        var response = await PreviewAsync(document, client);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await ReadAsync(response)).GetProperty("previewToken").GetString()!;
    }

    private static JsonNode WithoutExportTime(JsonObject document)
    {
        var copy = JsonNode.Parse(document.ToJsonString())!.AsObject();
        copy.Remove("exported_at");
        return copy;
    }

    [Fact]
    public async Task Export_is_a_download_with_the_documented_shape()
    {
        var response = await Client.GetAsync("/api/export");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentDisposition!.DispositionType.ShouldBe("attachment");
        response.Content.Headers.ContentDisposition.FileNameStar.ShouldBe("brewtrack-2026-11-18.json");
        var doc = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
        doc["format_version"]!.GetValue<int>().ShouldBe(3);
        doc["app_version"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        doc["exported_at"]!.GetValue<string>().ShouldStartWith("2026-11-18T09:00:00");
        doc["settings"]!.AsObject().Count.ShouldBe(11);
        doc["data"]!["audit_log"]!.AsArray().Count.ShouldBe(0);
    }

    [Fact]
    public async Task Export_includes_the_audit_log_in_snake_case()
    {
        await ChangeSettingAsync("ui.theme", "dark");

        var row = (await ExportAsync())["data"]!["audit_log"]![0]!.AsObject();

        row.Select(p => p.Key).ShouldBe(
            ["id", "at", "command_id", "undo_of", "command", "entity_type", "entity_id", "action", "before", "after"]);
        row["command"]!.GetValue<string>().ShouldBe("PatchSettings");
        row["after"]!["value"]!.GetValue<string>().ShouldBe("dark");
    }

    [Fact]
    public async Task Preview_reports_what_would_be_replaced_and_when_the_token_expires()
    {
        await ChangeSettingAsync("ui.theme", "dark");
        var document = await ExportAsync();

        var response = await PreviewAsync(document);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var preview = await ReadAsync(response);
        preview.GetProperty("previewToken").GetString().ShouldNotBeNullOrWhiteSpace();
        preview.GetProperty("formatVersion").GetInt32().ShouldBe(3);
        preview.GetProperty("upgradedFrom").ValueKind.ShouldBe(JsonValueKind.Null);
        preview.GetProperty("willReplace").GetProperty("settings").GetInt32().ShouldBe(11);
        preview.GetProperty("willReplace").GetProperty("audit_log").GetInt32().ShouldBe(1);
        preview.GetProperty("current").GetProperty("audit_log").GetInt32().ShouldBe(1);
        preview.GetProperty("expiresAt").GetDateTimeOffset().ShouldBe(Clock.UtcNow.AddMinutes(15));
    }

    [Fact]
    public async Task Preview_writes_nothing()
    {
        var document = await ExportAsync();
        document["settings"]!["ui.theme"] = "dark";

        await PreviewAsync(document);

        (await GetJsonAsync("/api/settings")).GetProperty("ui.theme").GetString().ShouldBe("system");
    }

    [Fact]
    public async Task Export_then_import_into_an_empty_database_then_export_again_gives_the_same_document()
    {
        // Build some history in the first database: two changes, one of them undone.
        await ChangeSettingAsync("units.system", "imperial");
        var theme = await ChangeSettingAsync("ui.theme", "dark");
        (await Client.PostAsync($"/api/commands/{theme}/undo", null)).EnsureSuccessStatusCode();
        var original = await ExportAsync();

        // A second, empty database.
        var database = "bt_" + Guid.NewGuid().ToString("N");
        var backups = Path.Combine(Path.GetTempPath(), "brewtrack-tests", Guid.NewGuid().ToString("N"));
        await using var other = new ApiFactory(Postgres.ConnectionStringFor(database), new FakeClock(), backups);
        try
        {
            using var otherClient = other.CreateClient();
            var token = await PreviewTokenAsync(original, otherClient);

            (await ImportAsync(token, client: otherClient)).StatusCode.ShouldBe(HttpStatusCode.OK);

            var restored = await ExportAsync(otherClient);
            JsonNode.DeepEquals(WithoutExportTime(restored), WithoutExportTime(original)).ShouldBeTrue(
                $"Restored export differs.\nOriginal: {original}\nRestored: {restored}");
        }
        finally
        {
            await other.DisposeAsync();
            await Postgres.DropDatabaseAsync(database);
            if (Directory.Exists(backups)) Directory.Delete(backups, recursive: true);
        }
    }

    [Fact]
    public async Task After_an_import_new_audit_rows_carry_on_numbering_after_the_restored_ones()
    {
        await ChangeSettingAsync("units.system", "imperial");
        await ChangeSettingAsync("ui.theme", "dark");
        var document = await ExportAsync();
        var maxId = document["data"]!["audit_log"]!.AsArray().Max(r => r!["id"]!.GetValue<long>());

        (await ImportAsync(await PreviewTokenAsync(document))).EnsureSuccessStatusCode();
        await ChangeSettingAsync("sync.interval_minutes", 60);

        await using var db = Factory.NewDb();
        (await db.AuditLog.MaxAsync(x => x.Id)).ShouldBe(maxId + 1);
        (await db.AuditLog.CountAsync()).ShouldBe(3);
    }

    [Fact]
    public async Task Import_replaces_the_current_data_and_saves_the_previous_data_to_a_backup_file_first()
    {
        await ChangeSettingAsync("units.system", "imperial");   // the data that will be replaced
        var document = await ExportAsync();
        document["settings"]!["units.system"] = "metric";
        document["settings"]!["ui.theme"] = "dark";
        document["data"]!["audit_log"] = new JsonArray();

        var response = await ImportAsync(await PreviewTokenAsync(document));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await ReadAsync(response);
        var settings = await GetJsonAsync("/api/settings");
        settings.GetProperty("units.system").GetString().ShouldBe("metric");
        settings.GetProperty("ui.theme").GetString().ShouldBe("dark");
        await using (var db = Factory.NewDb()) (await db.AuditLog.CountAsync()).ShouldBe(0);

        var backupFile = Path.Combine(BackupDirectory, result.GetProperty("backupFile").GetString()!);
        File.Exists(backupFile).ShouldBeTrue();
        var backup = JsonNode.Parse(await File.ReadAllTextAsync(backupFile))!;
        backup["settings"]!["units.system"]!.GetValue<string>().ShouldBe("imperial");
        backup["data"]!["audit_log"]!.AsArray().Count.ShouldBe(1);
    }

    [Fact]
    public async Task Import_without_confirmation_is_refused_and_changes_nothing()
    {
        var document = await ExportAsync();
        document["settings"]!["ui.theme"] = "dark";
        var token = await PreviewTokenAsync(document);

        var response = await ImportAsync(token, confirm: false);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ReadAsync(response)).GetProperty("code").GetString().ShouldBe("IMPORT_NOT_CONFIRMED");
        (await GetJsonAsync("/api/settings")).GetProperty("ui.theme").GetString().ShouldBe("system");
    }

    [Fact]
    public async Task Import_with_an_unknown_or_used_token_is_refused()
    {
        var unknown = await ImportAsync("not-a-real-token");
        unknown.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ReadAsync(unknown)).GetProperty("code").GetString().ShouldBe("IMPORT_TOKEN_EXPIRED");

        var token = await PreviewTokenAsync(await ExportAsync());
        (await ImportAsync(token)).EnsureSuccessStatusCode();
        var reused = await ImportAsync(token);
        reused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ReadAsync(reused)).GetProperty("code").GetString().ShouldBe("IMPORT_TOKEN_EXPIRED");
    }

    [Fact]
    public async Task A_file_from_a_newer_format_is_refused()
    {
        var document = await ExportAsync();
        document["format_version"] = 4;

        var response = await PreviewAsync(document);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync(response)).GetProperty("code").GetString().ShouldBe("IMPORT_FORMAT_UNSUPPORTED");
    }

    [Fact]
    public async Task A_file_that_is_not_an_export_is_refused()
    {
        var response = await PreviewAsync(new JsonObject { ["hello"] = "world" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync(response)).GetProperty("code").GetString().ShouldBe("IMPORT_INVALID");
    }

    [Fact]
    public async Task Problems_inside_the_file_are_listed_by_field_and_nothing_is_changed()
    {
        var document = await ExportAsync();
        document["settings"]!["ui.theme"] = "blue";
        document["settings"]!["made.up"] = 1;
        document["data"]!["mystery"] = new JsonArray();
        document["data"]!["audit_log"] = new JsonArray(new JsonObject { ["id"] = "x" });

        var response = await PreviewAsync(document);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await ReadAsync(response);
        problem.GetProperty("code").GetString().ShouldBe("IMPORT_INVALID");
        var errors = problem.GetProperty("errors").EnumerateObject().Select(p => p.Name).ToList();
        errors.ShouldContain("settings.ui.theme");
        errors.ShouldContain("settings.made.up");
        errors.ShouldContain("data.mystery");
        errors.ShouldContain("data.audit_log");
    }

    [Fact]
    public async Task A_failure_part_way_through_the_restore_rolls_everything_back()
    {
        await ChangeSettingAsync("units.system", "imperial");
        var before = WithoutExportTime(await ExportAsync());

        // Passes validation, but PostgreSQL refuses a NUL character in jsonb, so the insert fails after the delete.
        var document = await ExportAsync();
        document["settings"]!["ui.theme"] = "dark";
        document["data"]!["audit_log"]![0]!["before"] = JsonNode.Parse("{\"x\":\"\\u0000\"}");
        var token = await PreviewTokenAsync(document);

        var response = await ImportAsync(token);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);   // a database rule refused the data: reported clearly, not as a crash
        (await ReadAsync(response)).GetProperty("code").GetString().ShouldBe("IMPORT_INVALID");
        var after = WithoutExportTime(await ExportAsync());
        JsonNode.DeepEquals(after, before).ShouldBeTrue("The failed import left the data changed.");
    }
}

