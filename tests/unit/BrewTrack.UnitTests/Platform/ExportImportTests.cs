using System.Text.Json.Nodes;
using BrewTrack.Api.Common;
using BrewTrack.Api.Platform.Export;
using Shouldly;

namespace BrewTrack.UnitTests.Platform;

public class ExportImportTests
{
    private sealed class AddFieldUpgrader(int from, string field) : IImportUpgrader
    {
        public int FromVersion => from;

        public void Upgrade(JsonObject document) => document[field] = true;
    }

    private static JsonObject Document(int version) => new() { ["format_version"] = version };

    [Fact]
    public void The_current_export_format_is_version_2()
    {
        ExportFormat.CurrentVersion.ShouldBe(2);
    }

    [Fact]
    public void A_document_at_the_target_version_is_left_alone()
    {
        var doc = Document(2);

        ImportUpgrades.Apply(doc, [new AddFieldUpgrader(1, "x")], targetVersion: 2).ShouldBeNull();

        doc.ContainsKey("x").ShouldBeFalse();
    }

    [Fact]
    public void An_older_document_is_upgraded_one_step_at_a_time_in_order()
    {
        var doc = Document(1);

        var from = ImportUpgrades.Apply(doc, [new AddFieldUpgrader(2, "second"), new AddFieldUpgrader(1, "first")], targetVersion: 3);

        from.ShouldBe(1);
        doc["format_version"]!.GetValue<int>().ShouldBe(3);
        doc["first"]!.GetValue<bool>().ShouldBeTrue();
        doc["second"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public void A_missing_upgrade_step_is_reported_instead_of_guessing()
    {
        var ex = Should.Throw<AppException>(() => ImportUpgrades.Apply(Document(1), [], targetVersion: 2));

        ex.Code.ShouldBe("IMPORT_INVALID");
        ex.Status.ShouldBe(400);
    }

    private static JsonObject AuditRow(Action<JsonObject>? change = null)
    {
        var row = new JsonObject
        {
            ["id"] = 1,
            ["at"] = "2026-11-18T09:00:00.0000000Z",
            ["command_id"] = Guid.NewGuid().ToString(),
            ["undo_of"] = null,
            ["command"] = "PatchSettings",
            ["entity_type"] = "setting",
            ["entity_id"] = Guid.NewGuid().ToString(),
            ["action"] = "update",
            ["before"] = null,
            ["after"] = null,
        };
        change?.Invoke(row);
        return row;
    }

    private static IReadOnlyList<string> Validate(params JsonObject[] rows) =>
        new AuditLogExportTable().Validate(new JsonArray(rows.Select(r => (JsonNode)r).ToArray()));

    [Fact]
    public void A_well_formed_audit_row_is_valid()
    {
        Validate(AuditRow()).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("id", "not a number")]
    [InlineData("at", "yesterday")]
    [InlineData("command_id", "nope")]
    [InlineData("entity_id", "nope")]
    [InlineData("action", "explode")]
    [InlineData("command", "")]
    public void A_bad_field_is_reported_by_name(string field, string value)
    {
        var problems = Validate(AuditRow(r => r[field] = value));

        problems.ShouldHaveSingleItem().ShouldContain(field);
    }

    [Fact]
    public void A_repeated_id_is_reported()
    {
        Validate(AuditRow(), AuditRow()).ShouldHaveSingleItem().ShouldContain("repeated");
    }

    [Fact]
    public void A_row_that_is_not_an_object_is_reported()
    {
        new AuditLogExportTable().Validate(new JsonArray(JsonValue.Create(5)))
            .ShouldHaveSingleItem().ShouldContain("not an object");
    }
}
