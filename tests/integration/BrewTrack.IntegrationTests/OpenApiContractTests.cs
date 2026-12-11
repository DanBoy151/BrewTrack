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
        "keg_grid_get", "kegs_list", "kegs_create", "kegs_reorder", "kegs_get", "kegs_update", "kegs_retire", "kegs_restore", "kegs_fills",
        "keg_fills_list", "keg_fills_create", "brews_split_fills", "keg_fills_get", "keg_fills_update", "keg_fills_empty", "keg_fills_delete",
        "keg_loans_list", "kegs_loan", "keg_loans_update", "keg_loans_return",
        "tap_board_get",
        "tap_locations_list", "tap_locations_create", "tap_locations_reorder", "tap_locations_update", "tap_locations_retire", "tap_locations_restore",
        "tap_types_list", "tap_types_create", "tap_types_reorder", "tap_types_update", "tap_types_retire", "tap_types_restore",
        "taps_list", "taps_create", "taps_reorder", "taps_update", "taps_retire", "taps_restore", "taps_assign", "taps_clear", "taps_history",
        "integrations_refresh", "brewfather_batches_list", "brewfather_batches_get", "brewfather_batches_brew", "brewfather_recipes_list",
        "brewfather_recipes_get", "brewfather_inventory_list", "overrides_list", "overrides_set", "overrides_keep", "overrides_clear",
        "competitions_list", "competitions_create", "competitions_get", "competitions_update", "competitions_reset_deadlines",
        "competitions_retire", "competitions_restore", "competition_entries_list", "competition_entries_create", "competition_entries_get",
        "competition_entries_update", "competition_entries_result", "competition_entries_retire", "competition_entries_restore",
        "scoresheet_links_create", "scoresheet_links_delete", "medals_get", "boty_get", "notifications_list", "notifications_shown",
        "ingredients_report", "ingredients_lines", "ingredients_needs_grouping", "ingredients_charts", "ingredients_rederive",
        "ingredient_groups_list", "ingredient_groups_create", "ingredient_groups_rename", "ingredient_groups_delete", "ingredient_groups_merge",
        "ingredient_aliases_assign", "ingredient_aliases_unassign", "dashboard_get",
        "planning_brews", "planning_requirements",
        "tap_queue_get", "tap_queue_add", "tap_queue_reorder", "tap_queue_items_update", "tap_queue_items_remove",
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
