using System.Text.Json.Nodes;
using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Platform.Audit;
using BrewTrack.Api.Platform.Commands;
using Shouldly;

namespace BrewTrack.UnitTests.Brews;

public class BrewValidationTests
{
    private static readonly Guid Fermenter = Guid.NewGuid();
    private static readonly BrewValidators Brew = new();

    private static CreateBrewCommand NewBrew(
        string name = "Pale Ale", string? colour = null, decimal? volume = 20, Guid? fermenterId = null,
        DateOnly? start = null, int? weeks = null) =>
        new(name, "Best Bitter", colour, volume, null, fermenterId, start, weeks);

    // ---- Every request type has a validator -----------------------------------------------------------------

    [Fact]
    public void A_valid_unscheduled_brew_passes()
    {
        Brew.Validate(NewBrew()).ShouldBeEmpty();
    }

    [Fact]
    public void A_valid_scheduled_brew_passes()
    {
        Brew.Validate(NewBrew(fermenterId: Fermenter, start: new DateOnly(2026, 11, 23), weeks: 3)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_brew_name_is_rejected(string name)
    {
        Brew.Validate(NewBrew(name: name)).ShouldContainKey("name");
    }

    [Fact]
    public void An_over_long_brew_name_is_rejected()
    {
        Brew.Validate(NewBrew(name: new string('x', 121))).ShouldContainKey("name");
        Brew.Validate(NewBrew(name: new string('x', 120))).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("red")]
    [InlineData("#12345")]
    public void A_bad_colour_is_rejected(string colour)
    {
        Brew.Validate(NewBrew(colour: colour)).ShouldContainKey("colour");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(100000)]
    public void A_volume_that_is_not_positive_or_too_large_is_rejected(int litres)
    {
        Brew.Validate(NewBrew(volume: litres)).ShouldContainKey("volumeL");
    }

    [Fact]
    public void A_missing_volume_is_fine()
    {
        Brew.Validate(NewBrew(volume: null)).ShouldBeEmpty();
    }

    [Fact]
    public void Create_reports_a_half_filled_slot()
    {
        Should.Throw<AppException>(() => Brew.Validate(NewBrew(fermenterId: Fermenter))).Code.ShouldBe("SLOT_INCOMPLETE");
    }

    [Fact]
    public void Create_reports_a_start_week_that_is_not_a_monday()
    {
        Should.Throw<AppException>(() =>
            Brew.Validate(NewBrew(fermenterId: Fermenter, start: new DateOnly(2026, 11, 24), weeks: 2))).Code.ShouldBe("NOT_A_MONDAY");
    }

    [Fact]
    public void Update_requires_the_version()
    {
        var update = new UpdateBrewCommand(Guid.NewGuid(), "Pale Ale", null, "#E9A23B", null, null, null, null, null, "");

        Brew.Validate(update).ShouldContainKey("version");
    }

    [Fact]
    public void Update_checks_the_fields_and_the_slot_together()
    {
        var update = new UpdateBrewCommand(Guid.NewGuid(), "", null, "nope", null, null, Fermenter, new DateOnly(2026, 11, 23), 0, "1");

        var errors = Brew.Validate(update);

        errors.Keys.ShouldBe(["name", "colour", "durationWeeks"], ignoreOrder: true);
    }

    [Fact]
    public void Move_requires_a_monday_and_a_version()
    {
        Should.Throw<AppException>(() => Brew.Validate(new MoveBrewCommand(Guid.NewGuid(), Fermenter, new DateOnly(2026, 11, 25), "1")))
            .Code.ShouldBe("NOT_A_MONDAY");
        Brew.Validate(new MoveBrewCommand(Guid.NewGuid(), Fermenter, new DateOnly(2026, 11, 23), " ")).ShouldContainKey("version");
        Brew.Validate(new MoveBrewCommand(Guid.NewGuid(), Fermenter, new DateOnly(2026, 11, 23), "1")).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public void Resize_rejects_a_duration_below_one_week(int weeks)
    {
        Brew.Validate(new ResizeBrewCommand(Guid.NewGuid(), new DateOnly(2026, 11, 23), weeks, "1")).ShouldContainKey("durationWeeks");
    }

    [Fact]
    public void Resize_rejects_a_start_that_is_not_a_monday()
    {
        Should.Throw<AppException>(() => Brew.Validate(new ResizeBrewCommand(Guid.NewGuid(), new DateOnly(2026, 11, 26), 3, "1")))
            .Code.ShouldBe("NOT_A_MONDAY");
    }

    [Fact]
    public void Unschedule_delete_and_restore_require_the_version()
    {
        Brew.Validate(new UnscheduleBrewCommand(Guid.NewGuid(), "")).ShouldContainKey("version");
        Brew.Validate(new DeleteBrewCommand(Guid.NewGuid(), "")).ShouldContainKey("version");
        Brew.Validate(new RestoreBrewCommand(Guid.NewGuid(), "")).ShouldContainKey("version");
        Brew.Validate(new UnscheduleBrewCommand(Guid.NewGuid(), "7")).ShouldBeEmpty();
    }

    // ---- Fermenters -----------------------------------------------------------------------------------------

    [Fact]
    public void A_valid_fermenter_passes()
    {
        new CreateFermenterValidator().Validate(new CreateFermenterCommand("Conical 1", "conical", 60, true, true, null)).ShouldBeEmpty();
    }

    [Fact]
    public void A_fermenter_needs_a_name_a_type_and_a_positive_capacity()
    {
        var errors = new CreateFermenterValidator().Validate(new CreateFermenterCommand(" ", "", 0, false, false, null));

        errors.Keys.ShouldBe(["name", "type", "capacityL"], ignoreOrder: true);
    }

    [Fact]
    public void Fermenter_update_needs_the_version()
    {
        new UpdateFermenterValidator()
            .Validate(new UpdateFermenterCommand(Guid.NewGuid(), "A", "bucket", 25, false, false, null, ""))
            .ShouldContainKey("version");
    }

    [Fact]
    public void Retire_and_restore_need_the_version()
    {
        var validator = new VersionedFermenterValidator();

        validator.Validate(new RetireFermenterCommand(Guid.NewGuid(), "")).ShouldContainKey("version");
        validator.Validate(new RestoreFermenterCommand(Guid.NewGuid(), "")).ShouldContainKey("version");
        validator.Validate(new RetireFermenterCommand(Guid.NewGuid(), "3")).ShouldBeEmpty();
    }

    [Fact]
    public void Reorder_needs_a_non_empty_list_without_repeats()
    {
        var validator = new ReorderFermentersValidator();
        var id = Guid.NewGuid();

        validator.Validate(new ReorderFermentersCommand([])).ShouldContainKey("ids");
        validator.Validate(new ReorderFermentersCommand([id, id])).ShouldContainKey("ids");
        validator.Validate(new ReorderFermentersCommand([id, Guid.NewGuid()])).ShouldBeEmpty();
    }
}

public class RowJsonTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 18, 6, 30, 15, TimeSpan.Zero);

    [Fact]
    public void A_fermenter_survives_a_round_trip_through_its_snapshot()
    {
        var row = new FermenterRow
        {
            Id = Guid.NewGuid(), Name = "Conical 1", Type = "conical", CapacityL = 60.5m, PressureCapable = true,
            TempControlled = true, SortOrder = 2, Notes = "left side", RetiredAt = At, CreatedAt = At, UpdatedAt = At.AddMinutes(1),
        };

        var copy = new FermenterRow { Name = "", Type = "" };
        RowJson.ApplyFermenter(RowJson.Fermenter(row), copy, includeIdentity: true);

        JsonNode.DeepEquals(RowJson.Fermenter(copy), RowJson.Fermenter(row)).ShouldBeTrue();
        copy.CapacityL.ShouldBe(60.5m);
        copy.RetiredAt.ShouldBe(At);
    }

    [Fact]
    public void A_brew_survives_a_round_trip_through_its_snapshot()
    {
        var row = new BrewRow
        {
            Id = Guid.NewGuid(), Name = "Pale Ale", Style = "Best Bitter", Colour = "#3F6BB5", FermenterId = Guid.NewGuid(),
            StartWeek = new DateOnly(2026, 11, 23), DurationWeeks = 3, VolumeL = 20.25m, Notes = "dry hop", CreatedAt = At, UpdatedAt = At,
        };

        var copy = new BrewRow { Name = "", Colour = "" };
        RowJson.ApplyBrew(RowJson.Brew(row), copy, includeIdentity: true);

        JsonNode.DeepEquals(RowJson.Brew(copy), RowJson.Brew(row)).ShouldBeTrue();
        copy.StartWeek.ShouldBe(new DateOnly(2026, 11, 23));
        copy.VolumeL.ShouldBe(20.25m);
    }

    [Fact]
    public void An_unscheduled_brew_snapshot_has_a_null_slot()
    {
        var json = RowJson.Brew(new BrewRow { Id = Guid.NewGuid(), Name = "x", Colour = "#E9A23B", CreatedAt = At, UpdatedAt = At });

        json["fermenter_id"].ShouldBeNull();
        json["start_week"].ShouldBeNull();
        json["duration_weeks"].ShouldBeNull();
    }

    [Fact]
    public void Snapshots_compare_equal_whether_a_decimal_has_trailing_zeros_or_not()
    {
        // The database returns 60.00 where the application held 60.
        var a = new FermenterRow { Id = Guid.Empty, Name = "a", Type = "t", CapacityL = 60m, CreatedAt = At, UpdatedAt = At };
        var b = new FermenterRow { Id = Guid.Empty, Name = "a", Type = "t", CapacityL = 60.00m, CreatedAt = At, UpdatedAt = At };

        JsonNode.DeepEquals(RowJson.Fermenter(a), RowJson.Fermenter(b)).ShouldBeTrue();
    }

    [Fact]
    public void A_row_counts_as_unchanged_when_only_updated_at_differs()
    {
        var recorded = new BrewRow { Id = Guid.Empty, Name = "x", Colour = "#E9A23B", CreatedAt = At, UpdatedAt = At };
        var current = new BrewRow { Id = Guid.Empty, Name = "x", Colour = "#E9A23B", CreatedAt = At, UpdatedAt = At.AddHours(1) };

        RowJson.SameContent(RowJson.Brew(current), RowJson.Brew(recorded)).ShouldBeTrue();
    }

    [Fact]
    public void A_row_counts_as_changed_when_any_real_field_differs()
    {
        var recorded = new BrewRow { Id = Guid.Empty, Name = "x", Colour = "#E9A23B", CreatedAt = At, UpdatedAt = At };
        var current = new BrewRow { Id = Guid.Empty, Name = "y", Colour = "#E9A23B", CreatedAt = At, UpdatedAt = At };

        RowJson.SameContent(RowJson.Brew(current), RowJson.Brew(recorded)).ShouldBeFalse();
    }

    [Fact]
    public void Timestamps_are_cut_to_the_microseconds_postgres_keeps()
    {
        var precise = At.AddTicks(1234567);   // 7 fractional digits

        RowJson.Stamp(precise).ShouldBe("2026-11-18T06:30:15.123456Z");
        RowJson.Micro(precise).Ticks.ShouldBe(precise.Ticks - (precise.Ticks % 10));
    }

    [Theory]
    [InlineData(null, "update")]
    [InlineData("2026-11-18T06:30:15.000000Z", "retire")]
    public void The_audit_action_follows_the_retired_marker(string? retiredAfter, string expected)
    {
        var before = new JsonObject { ["retired_at"] = null };
        var after = new JsonObject { ["retired_at"] = retiredAfter };

        RowJson.ActionFor(before, after, "retired_at", "retire", "restore").ShouldBe(expected);
    }

    [Fact]
    public void Clearing_the_marker_is_a_restore()
    {
        var before = new JsonObject { ["deleted_at"] = "2026-11-18T06:30:15.000000Z" };
        var after = new JsonObject { ["deleted_at"] = null };

        RowJson.ActionFor(before, after, "deleted_at", "delete", "restore").ShouldBe("restore");
    }
}

public class BrewHistorySummaryTests
{
    private static readonly Guid Bucket = Guid.NewGuid();
    private static readonly Guid Conical = Guid.NewGuid();
    private static readonly Dictionary<Guid, string> Names = new() { [Bucket] = "Bucket A", [Conical] = "Conical 2" };

    private static JsonObject Brew(Guid? fermenter, string? start, int? weeks, string name = "Pale Ale") => new()
    {
        ["name"] = name,
        ["fermenter_id"] = fermenter?.ToString(),
        ["start_week"] = start,
        ["duration_weeks"] = weeks,
    };

    private static AuditRecord Row(string command, string action, JsonNode? before, JsonNode? after, Guid? undoOf = null) =>
        new(1, DateTimeOffset.UtcNow, Guid.NewGuid(), undoOf, command, "brew", Guid.NewGuid(), action, before, after);

    [Fact]
    public void A_move_names_both_places()
    {
        var row = Row("MoveBrew", "update", Brew(Bucket, "2026-11-16", 3), Brew(Conical, "2026-11-23", 3));

        HistorySummary.Build(row, Names).ShouldBe("Moved Pale Ale from Bucket A W47–W49 to Conical 2 W48–W50");
    }

    [Fact]
    public void A_resize_shows_the_old_and_new_span()
    {
        var row = Row("ResizeBrew", "update", Brew(Bucket, "2026-11-23", 3), Brew(Bucket, "2026-11-23", 4));

        HistorySummary.Build(row, Names).ShouldBe("Resized Pale Ale from Bucket A W48–W50 to Bucket A W48–W51");
    }

    [Fact]
    public void A_span_across_the_new_year_reads_w53_then_w01()
    {
        var row = Row("MoveBrew", "update", Brew(Bucket, "2026-12-14", 2), Brew(Bucket, "2026-12-28", 2));

        HistorySummary.Build(row, Names).ShouldBe("Moved Pale Ale from Bucket A W51–W52 to Bucket A W53–W01");
    }

    [Fact]
    public void Unscheduling_reads_naturally()
    {
        var row = Row("UnscheduleBrew", "update", Brew(Bucket, "2026-11-23", 3), Brew(null, null, null));

        HistorySummary.Build(row, Names).ShouldBe("Moved Pale Ale to unscheduled");
    }

    [Fact]
    public void Placing_an_unscheduled_brew_reads_as_a_move_from_unscheduled()
    {
        var row = Row("MoveBrew", "update", Brew(null, null, null), Brew(Bucket, "2026-11-23", 3));

        HistorySummary.Build(row, Names).ShouldBe("Moved Pale Ale from unscheduled to Bucket A W48–W50");
    }

    [Fact]
    public void Create_delete_and_restore_are_named()
    {
        HistorySummary.Build(Row("CreateBrew", "create", null, Brew(null, null, null)), Names).ShouldBe("Created brew Pale Ale");
        HistorySummary.Build(Row("DeleteBrew", "delete", Brew(null, null, null), Brew(null, null, null)), Names).ShouldBe("Deleted brew Pale Ale");
        HistorySummary.Build(Row("RestoreBrew", "restore", Brew(null, null, null), Brew(null, null, null)), Names).ShouldBe("Restored brew Pale Ale");
    }

    [Fact]
    public void An_editor_save_reads_as_edited()
    {
        var row = Row("UpdateBrew", "update", Brew(Bucket, "2026-11-23", 3), Brew(Bucket, "2026-11-23", 3, "Pale Ale 2"));

        HistorySummary.Build(row, Names).ShouldBe("Edited brew Pale Ale 2");
    }

    [Fact]
    public void A_missing_fermenter_name_falls_back_to_just_the_weeks()
    {
        var row = Row("MoveBrew", "update", Brew(Bucket, "2026-11-16", 1), Brew(Conical, "2026-11-23", 1));

        HistorySummary.Build(row).ShouldBe("Moved Pale Ale from W47 to W48");
    }

    [Fact]
    public void An_undo_is_prefixed()
    {
        var row = Row("Undo", "update", Brew(Conical, "2026-11-23", 3), Brew(Bucket, "2026-11-16", 3), undoOf: Guid.NewGuid());

        HistorySummary.Build(row, Names).ShouldStartWith("Undid: ");
    }

    [Fact]
    public void Fermenter_rows_are_named()
    {
        static AuditRecord F(string command, string action, string name) => new(
            1, DateTimeOffset.UtcNow, Guid.NewGuid(), null, command, "fermenter", Guid.NewGuid(), action,
            action == "create" ? null : new JsonObject { ["name"] = name }, new JsonObject { ["name"] = name });

        HistorySummary.Build(F("CreateFermenter", "create", "Bucket A")).ShouldBe("Added fermenter Bucket A");
        HistorySummary.Build(F("RetireFermenter", "retire", "Bucket A")).ShouldBe("Retired fermenter Bucket A");
        HistorySummary.Build(F("RestoreFermenter", "restore", "Bucket A")).ShouldBe("Restored fermenter Bucket A");
        HistorySummary.Build(F("UpdateFermenter", "update", "Bucket A")).ShouldBe("Edited fermenter Bucket A");
        HistorySummary.Build(F("ReorderFermenters", "update", "Bucket A")).ShouldBe("Reordered fermenters (Bucket A moved)");
    }
}

public class BrewExportTableTests
{
    private static JsonObject Brew(Action<JsonObject>? change = null)
    {
        var row = new JsonObject
        {
            ["id"] = Guid.NewGuid().ToString(),
            ["name"] = "Pale Ale",
            ["style"] = null,
            ["colour"] = "#3F6BB5",
            ["fermenter_id"] = Guid.NewGuid().ToString(),
            ["start_week"] = "2026-11-23",
            ["duration_weeks"] = 3,
            ["volume_l"] = 20,
            ["notes"] = null,
            ["source"] = "planned",
            ["bf_batch_id"] = null,
            ["bf_recipe_id"] = null,
            ["deleted_at"] = null,
            ["created_at"] = "2026-11-18T06:30:15.000000Z",
            ["updated_at"] = "2026-11-18T06:30:15.000000Z",
        };
        change?.Invoke(row);
        return row;
    }

    private static JsonObject Fermenter(Action<JsonObject>? change = null)
    {
        var row = new JsonObject
        {
            ["id"] = Guid.NewGuid().ToString(),
            ["name"] = "Conical 1",
            ["type"] = "conical",
            ["capacity_l"] = 60,
            ["pressure_capable"] = true,
            ["temp_controlled"] = true,
            ["sort_order"] = 0,
            ["notes"] = null,
            ["retired_at"] = null,
            ["created_at"] = "2026-11-18T06:30:15.000000Z",
            ["updated_at"] = "2026-11-18T06:30:15.000000Z",
        };
        change?.Invoke(row);
        return row;
    }

    private static IReadOnlyList<string> CheckBrews(params JsonObject[] rows) => new BrewExportTable().Validate(new JsonArray(rows));

    private static IReadOnlyList<string> CheckFermenters(params JsonObject[] rows) => new FermenterExportTable().Validate(new JsonArray(rows));

    [Fact]
    public void Valid_rows_pass()
    {
        CheckBrews(Brew()).ShouldBeEmpty();
        CheckBrews(Brew(r => { r["fermenter_id"] = null; r["start_week"] = null; r["duration_weeks"] = null; })).ShouldBeEmpty();
        CheckFermenters(Fermenter()).ShouldBeEmpty();
    }

    [Fact]
    public void A_start_week_that_is_not_a_monday_is_reported()
    {
        CheckBrews(Brew(r => r["start_week"] = "2026-11-24")).ShouldContain(p => p.Contains("not a Monday"));
    }

    [Fact]
    public void A_half_filled_slot_is_reported()
    {
        CheckBrews(Brew(r => r["duration_weeks"] = null)).ShouldContain(p => p.Contains("part of a slot"));
    }

    [Fact]
    public void A_bad_colour_source_or_duration_is_reported()
    {
        CheckBrews(Brew(r => r["colour"] = "blue")).ShouldContain(p => p.Contains("colour"));
        CheckBrews(Brew(r => r["source"] = "imported")).ShouldContain(p => p.Contains("source"));
        CheckBrews(Brew(r => r["duration_weeks"] = 0)).ShouldContain(p => p.Contains("duration_weeks"));
    }

    [Fact]
    public void A_repeated_id_is_reported()
    {
        var id = Guid.NewGuid();

        CheckBrews(Brew(r => r["id"] = id.ToString()), Brew(r => r["id"] = id.ToString())).ShouldContain(p => p.Contains("repeated"));
        CheckFermenters(Fermenter(r => r["id"] = id.ToString()), Fermenter(r => { r["id"] = id.ToString(); r["name"] = "Other"; })).ShouldContain(p => p.Contains("repeated"));
    }

    [Fact]
    public void Two_active_fermenters_with_the_same_name_ignoring_case_are_reported()
    {
        CheckFermenters(Fermenter(), Fermenter(r => r["name"] = "CONICAL 1")).ShouldContain(p => p.Contains("another active fermenter"));
    }

    [Fact]
    public void A_retired_fermenter_may_share_a_name_with_an_active_one()
    {
        CheckFermenters(Fermenter(), Fermenter(r => r["retired_at"] = "2026-11-18T06:30:15.000000Z")).ShouldBeEmpty();
    }

    [Fact]
    public void A_non_positive_capacity_is_reported()
    {
        CheckFermenters(Fermenter(r => r["capacity_l"] = 0)).ShouldContain(p => p.Contains("capacity_l"));
    }
}
