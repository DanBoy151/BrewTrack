using System.Text.Json;
using System.Text.Json.Nodes;
using BrewTrack.IntegrationTests.Infrastructure;
using BrewTrack.TestSupport;
using Shouldly;

namespace BrewTrack.IntegrationTests;

/// <summary>
/// The OpenAPI document is committed (docs/openapi.json) so a contract change shows up in review, and the TypeScript
/// client is generated from it. This test fails when the API no longer matches the committed document.
/// To accept an intended change, run with the environment variable UPDATE_OPENAPI=1 and commit the result.
/// </summary>
[Collection(PostgresCollection.Name)]
public class OpenApiContractTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    private static readonly string[] ExpectedOperations =
    [
        "status_get", "settings_get", "settings_patch", "history_list", "history_get",
        "commands_undo", "export_get", "import_preview", "import_run",
        "calendar_get",
        "fermenters_list", "fermenters_create", "fermenters_get", "fermenters_update", "fermenters_retire",
        "fermenters_restore", "fermenters_reorder",
        "brews_list", "brews_create", "brews_get", "brews_update", "brews_move", "brews_resize", "brews_unschedule",
        "brews_duplicate", "brews_delete", "brews_restore",
    ];

    private async Task<JsonObject> GeneratedDocumentAsync()
    {
        var document = JsonNode.Parse(await Client.GetStringAsync("/api/openapi.json"))!.AsObject();
        document.Remove("servers");   // depends on the host the document was fetched from
        return document;
    }

    [Fact]
    public async Task Every_endpoint_has_a_stable_operation_id()
    {
        var document = await GeneratedDocumentAsync();

        var ids = document["paths"]!.AsObject()
            .SelectMany(p => p.Value!.AsObject().Select(o => o.Value!["operationId"]?.GetValue<string>()))
            .ToList();

        ids.ShouldNotContain((string?)null);
        ids.Order().ShouldBe(ExpectedOperations.Order());
    }

    [Fact]
    public async Task The_health_check_is_not_part_of_the_api_description()
    {
        var document = await GeneratedDocumentAsync();

        document["paths"]!.AsObject().ContainsKey("/health").ShouldBeFalse();
    }

    [Fact]
    public async Task The_committed_openapi_document_matches_the_api()
    {
        var generated = (await GeneratedDocumentAsync()).ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        var path = Path.Combine(DateVectors.RepositoryRoot(), "docs", "openapi.json");

        if (Environment.GetEnvironmentVariable("UPDATE_OPENAPI") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, generated + "\n");
            return;
        }

        File.Exists(path).ShouldBeTrue("docs/openapi.json is missing. Run the tests once with UPDATE_OPENAPI=1 and commit it.");
        var committed = JsonNode.Parse(await File.ReadAllTextAsync(path));
        JsonNode.DeepEquals(committed, JsonNode.Parse(generated)).ShouldBeTrue(
            "The API no longer matches docs/openapi.json. If the change is intended, run the tests with UPDATE_OPENAPI=1, " +
            "regenerate the TypeScript client (npm run api:generate in src/web) and commit both.");
    }
}
