using System.Text.Json.Nodes;
using BrewTrack.Api.Platform.Audit;
using BrewTrack.Api.Platform.Commands;
using Shouldly;

namespace BrewTrack.UnitTests.Platform;

public class HistorySummaryTests
{
    private static AuditRecord Setting(string action, JsonNode? before, JsonNode? after, Guid? undoOf = null) =>
        new(1, DateTimeOffset.UtcNow, Guid.NewGuid(), undoOf, "PatchSettings", "setting", Guid.NewGuid(), action, before, after);

    private static JsonObject Snap(string key, JsonNode value) => new() { ["key"] = key, ["value"] = value };

    [Fact]
    public void A_changed_setting_reads_as_from_and_to()
    {
        var row = Setting(AuditActions.Update, Snap("units.system", "metric"), Snap("units.system", "imperial"));

        HistorySummary.Build(row).ShouldBe("Changed units.system from metric to imperial");
    }

    [Fact]
    public void A_numeric_setting_shows_the_number()
    {
        var row = Setting(AuditActions.Update, Snap("sync.interval_minutes", 180), Snap("sync.interval_minutes", 60));

        HistorySummary.Build(row).ShouldBe("Changed sync.interval_minutes from 180 to 60");
    }

    [Fact]
    public void A_new_setting_reads_as_set_to()
    {
        var row = Setting(AuditActions.Create, null, Snap("ui.theme", "dark"));

        HistorySummary.Build(row).ShouldBe("Set ui.theme to dark");
    }

    [Fact]
    public void An_undo_row_is_prefixed()
    {
        var row = Setting(AuditActions.Update, Snap("ui.theme", "dark"), Snap("ui.theme", "light"), undoOf: Guid.NewGuid());

        HistorySummary.Build(row).ShouldBe("Undid: Changed ui.theme from dark to light");
    }

    [Fact]
    public void An_unknown_entity_type_falls_back_to_the_command_name()
    {
        var row = new AuditRecord(1, DateTimeOffset.UtcNow, Guid.NewGuid(), null, "MoveBarrel", "barrel", Guid.NewGuid(),
            AuditActions.Update, null, null);

        HistorySummary.Build(row).ShouldBe("Move barrel: update barrel");
    }
}
