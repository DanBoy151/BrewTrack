using System.Text.Json.Nodes;
using BrewTrack.Api.Common;
using BrewTrack.Api.Kegs;
using BrewTrack.Api.Platform.Audit;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Export;
using BrewTrack.Api.Platform.Rows;
using BrewTrack.Api.Taps;
using Shouldly;

namespace BrewTrack.UnitTests.Kegs;

public class KegValidationTests
{
    private static readonly KegValidators Kegs = new();
    private static readonly TapValidators Taps = new();
    private static readonly DateOnly Monday = new(2026, 11, 16);

    private static CreateFillCommand Fill(
        Guid? brew = null, string? label = "House Pale", decimal volume = 19, DateOnly? filled = null, DateOnly? expectedEmpty = null, string? status = null) =>
        new(Guid.NewGuid(), brew, label, volume, filled ?? Monday, expectedEmpty, status, null);

    // ---- Kegs -------------------------------------------------------------------------------------------------

    [Fact]
    public void A_valid_keg_passes()
    {
        Kegs.Validate(new CreateKegCommand("Keg 07", 19, "corny ball-lock", null)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("", 19, "corny", "name")]
    [InlineData("Keg", 0, "corny", "volumeL")]
    [InlineData("Keg", -5, "corny", "volumeL")]
    [InlineData("Keg", 19, " ", "type")]
    public void A_keg_needs_a_name_a_positive_volume_and_a_type(string name, double volume, string type, string field)
    {
        Kegs.Validate(new CreateKegCommand(name, (decimal)volume, type, null)).ShouldContainKey(field);
    }

    [Fact]
    public void Every_versioned_keg_command_asks_for_the_version()
    {
        Kegs.Validate(new UpdateKegCommand(Guid.NewGuid(), "Keg", 19, "corny", null, "")).ShouldContainKey("version");
        Kegs.Validate(new RetireKegCommand(Guid.NewGuid(), "")).ShouldContainKey("version");
        Kegs.Validate(new RestoreKegCommand(Guid.NewGuid(), " ")).ShouldContainKey("version");
        Kegs.Validate(new EmptyFillCommand(Guid.NewGuid(), null, "")).ShouldContainKey("version");
        Kegs.Validate(new DeleteFillCommand(Guid.NewGuid(), "")).ShouldContainKey("version");
        Kegs.Validate(new UpdateLoanCommand(Guid.NewGuid(), "Sam", Monday, Monday, null, "")).ShouldContainKey("version");
        Kegs.Validate(new ReturnLoanCommand(Guid.NewGuid(), null, "")).ShouldContainKey("version");
    }

    [Fact]
    public void A_reorder_needs_a_list_with_no_repeats()
    {
        var id = Guid.NewGuid();
        Kegs.Validate(new ReorderKegsCommand([])).ShouldContainKey("ids");
        Kegs.Validate(new ReorderKegsCommand([id, id])).ShouldContainKey("ids");
        Kegs.Validate(new ReorderKegsCommand([id, Guid.NewGuid()])).ShouldBeEmpty();
    }

    // ---- Fills ------------------------------------------------------------------------------------------------

    [Fact]
    public void A_fill_with_a_label_or_a_brew_passes()
    {
        Kegs.Validate(Fill()).ShouldBeEmpty();
        Kegs.Validate(Fill(brew: Guid.NewGuid(), label: null)).ShouldBeEmpty();
    }

    [Fact]
    public void A_fill_needs_a_beer_to_be_named()
    {
        Kegs.Validate(Fill(label: null)).ShouldContainKey("label");
        Kegs.Validate(Fill(label: "  ")).ShouldContainKey("label");
    }

    [Fact]
    public void A_fill_volume_must_be_more_than_nothing_but_may_exceed_the_keg()
    {
        Kegs.Validate(Fill(volume: 0)).ShouldContainKey("volumeL");
        Kegs.Validate(Fill(volume: 60)).ShouldBeEmpty();   // too big is a warning when saved, not a validation error
    }

    [Fact]
    public void A_week_that_is_not_a_monday_is_refused_with_its_own_code()
    {
        var ex = Should.Throw<AppException>(() => Kegs.Validate(Fill(filled: new DateOnly(2026, 11, 18))));
        ex.Code.ShouldBe("NOT_A_MONDAY");
        ex.Errors!.ShouldContainKey("filledWeek");

        Should.Throw<AppException>(() => Kegs.Validate(Fill(expectedEmpty: new DateOnly(2026, 12, 3)))).Errors!.ShouldContainKey("expectedEmptyWeek");
    }

    [Fact]
    public void An_expected_empty_week_cannot_come_before_the_fill_week()
    {
        Kegs.Validate(Fill(expectedEmpty: Monday.AddDays(-7))).ShouldContainKey("expectedEmptyWeek");
        Kegs.Validate(Fill(expectedEmpty: Monday)).ShouldBeEmpty();
    }

    [Fact]
    public void Only_the_three_statuses_are_allowed()
    {
        Kegs.Validate(Fill(status: "lost")).ShouldContainKey("status");
        foreach (var status in new[] { "planned", "filled", "emptied" }) Kegs.Validate(Fill(status: status)).ShouldBeEmpty();
    }

    [Fact]
    public void A_split_needs_fills_and_each_one_is_checked_with_its_index()
    {
        var brew = Guid.NewGuid();
        Kegs.Validate(new SplitBrewFillsCommand(brew, [])).ShouldContainKey("fills");

        var bad = new SplitBrewFillsCommand(brew, [
            new SplitFillItem(Guid.NewGuid(), 19, Monday, null, null, null),
            new SplitFillItem(Guid.NewGuid(), 0, Monday, null, null, null),
        ]);
        var errors = Kegs.Validate(bad);
        errors.ShouldContainKey("fills[1].volumeL");
        errors.ShouldNotContainKey("fills[0].volumeL");
    }

    // ---- Loans ------------------------------------------------------------------------------------------------

    [Fact]
    public void A_loan_needs_a_borrower_and_a_return_date_on_or_after_the_date_out()
    {
        Kegs.Validate(new LoanKegCommand(Guid.NewGuid(), "Sam", Monday, Monday.AddDays(21), null)).ShouldBeEmpty();
        Kegs.Validate(new LoanKegCommand(Guid.NewGuid(), " ", Monday, Monday, null)).ShouldContainKey("borrower");
        Kegs.Validate(new LoanKegCommand(Guid.NewGuid(), "Sam", Monday, Monday.AddDays(-1), null)).ShouldContainKey("expectedReturn");
    }

    // ---- Taps -------------------------------------------------------------------------------------------------

    [Fact]
    public void A_lookup_needs_a_known_kind_and_a_name()
    {
        Taps.Validate(new CreateLookupCommand("location", "Kitchen")).ShouldBeEmpty();
        Taps.Validate(new CreateLookupCommand("shelf", "Kitchen")).ShouldContainKey("kind");
        Taps.Validate(new CreateLookupCommand("type", " ")).ShouldContainKey("name");
        Taps.Validate(new UpdateLookupCommand("type", Guid.NewGuid(), "Side pour", "")).ShouldContainKey("version");
    }

    [Fact]
    public void A_tap_needs_a_name_and_the_versioned_commands_a_version()
    {
        Taps.Validate(new CreateTapCommand("Tap 1", Guid.NewGuid(), Guid.NewGuid(), null)).ShouldBeEmpty();
        Taps.Validate(new CreateTapCommand("", Guid.NewGuid(), Guid.NewGuid(), null)).ShouldContainKey("name");
        Taps.Validate(new RetireTapCommand(Guid.NewGuid(), "")).ShouldContainKey("version");
        Taps.Validate(new RemoveQueueItemCommand(Guid.NewGuid(), "")).ShouldContainKey("version");
        Taps.Validate(new UpdateQueueItemCommand(Guid.NewGuid(), null, null, null, null, "")).ShouldContainKey("version");
    }

    [Fact]
    public void A_queue_position_starts_at_one_and_orders_need_complete_lists()
    {
        Taps.Validate(new AddQueueItemCommand(Guid.NewGuid(), Guid.NewGuid(), null, null, null, 0)).ShouldContainKey("position");
        Taps.Validate(new AddQueueItemCommand(Guid.NewGuid(), Guid.NewGuid(), null, null, null, 1)).ShouldBeEmpty();
        Taps.Validate(new ReorderQueueCommand(Guid.NewGuid(), [])).ShouldContainKey("ids");
        Taps.Validate(new ReorderTapsCommand([])).ShouldContainKey("items");
        var tap = Guid.NewGuid();
        var location = Guid.NewGuid();
        Taps.Validate(new ReorderTapsCommand([new TapOrderItem(tap, location), new TapOrderItem(tap, location)])).ShouldContainKey("items");
    }

    // ---- Snapshots --------------------------------------------------------------------------------------------

    [Fact]
    public void A_fill_survives_a_round_trip_through_its_snapshot()
    {
        var row = new KegFillRow
        {
            Id = Guid.NewGuid(), KegId = Guid.NewGuid(), BrewId = Guid.NewGuid(), Label = "Stout", VolumeL = 18.5m,
            FilledWeek = Monday, ExpectedEmptyWeek = Monday.AddDays(35), Status = "filled", Notes = "n",
            CreatedAt = new DateTimeOffset(2026, 11, 1, 12, 30, 15, TimeSpan.Zero).AddTicks(1230),
            UpdatedAt = new DateTimeOffset(2026, 11, 2, 12, 30, 15, TimeSpan.Zero),
        };

        var json = RowMapper<KegFillRow>.ToJson(row);
        var back = RowMapper<KegFillRow>.FromJson(JsonNode.Parse(json.ToJsonString())!);

        back.ShouldBeEquivalentTo(row);
        RowMapper<KegFillRow>.ToJson(back).ToJsonString().ShouldBe(json.ToJsonString());
    }

    [Fact]
    public void Snapshots_use_snake_case_names_hold_ids_as_strings_and_leave_out_the_version()
    {
        var json = RowMapper<KegFillRow>.ToJson(new KegFillRow { Id = Guid.NewGuid(), KegId = Guid.NewGuid(), VolumeL = 5, FilledWeek = Monday });

        json["keg_id"]!.GetValueKind().ShouldBe(System.Text.Json.JsonValueKind.String);
        json["expected_empty_week"].ShouldBeNull();
        json.ContainsKey("volume_l").ShouldBeTrue();
        json.ContainsKey("version").ShouldBeFalse();
        json["filled_week"]!.GetValue<string>().ShouldBe("2026-11-16");
    }

    [Fact]
    public void Staleness_compares_content_and_ignores_the_change_time()
    {
        var row = new KegRow { Id = Guid.NewGuid(), Name = "Keg 1", VolumeL = 19, Type = "corny", UpdatedAt = DateTimeOffset.UtcNow };
        var recorded = RowMapper<KegRow>.ToJson(row);
        row.UpdatedAt = row.UpdatedAt.AddHours(1);
        RowJson_SameContent(row, recorded).ShouldBeTrue();
        row.Name = "Keg 2";
        RowJson_SameContent(row, recorded).ShouldBeFalse();
    }

    private static bool RowJson_SameContent(KegRow row, JsonNode recorded) =>
        BrewTrack.Api.Brews.RowJson.SameContent(RowMapper<KegRow>.ToJson(row), recorded);

    [Fact]
    public void Both_lookup_tables_share_one_snapshot_shape()
    {
        var json = RowMapper<TapTypeRow>.ToJson(new TapTypeRow { Id = Guid.NewGuid(), Name = "Normal", SortOrder = 2 });
        json.Select(p => p.Key).ShouldBe(["id", "name", "sort_order", "retired_at", "created_at", "updated_at"], ignoreOrder: true);
    }

    // ---- Export validation ------------------------------------------------------------------------------------

    private static IExportTable KegFillTable()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddKegsAndTaps();
        return services.Where(d => d.ServiceType == typeof(IExportTable)).Select(d => (IExportTable)d.ImplementationInstance!).First(t => t.Name == "keg_fill");
    }

    private static JsonObject ValidFill() => RowMapper<KegFillRow>.ToJson(new KegFillRow
    {
        Id = Guid.NewGuid(), KegId = Guid.NewGuid(), Label = "Stout", VolumeL = 19, FilledWeek = Monday, Status = "filled",
        CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
    });

    [Fact]
    public void A_good_fill_row_validates_and_bad_ones_are_named()
    {
        var table = KegFillTable();
        table.Validate(new JsonArray(ValidFill())).ShouldBeEmpty();

        var notMonday = ValidFill();
        notMonday["filled_week"] = "2026-11-18";
        table.Validate(new JsonArray(notMonday)).ShouldContain(p => p.Contains("filled_week") && p.Contains("Monday"));

        var noBeer = ValidFill();
        noBeer["label"] = null;
        table.Validate(new JsonArray(noBeer)).ShouldContain(p => p.Contains("brew_id or a label"));

        var emptiedWithoutWeek = ValidFill();
        emptiedWithoutWeek["status"] = "emptied";
        table.Validate(new JsonArray(emptiedWithoutWeek)).ShouldContain(p => p.Contains("emptied_week"));

        var missing = ValidFill();
        missing.Remove("keg_id");
        table.Validate(new JsonArray(missing)).ShouldContain(p => p.Contains("keg_id") && p.Contains("required"));

        var duplicate = ValidFill();
        table.Validate(new JsonArray(duplicate, duplicate.DeepClone())).ShouldContain(p => p.Contains("repeated"));
    }

    // ---- History summaries ------------------------------------------------------------------------------------

    private static AuditRecord Row(string command, string entity, string action, JsonNode? before, JsonNode? after) =>
        new(1, DateTimeOffset.UtcNow, Guid.NewGuid(), null, command, entity, Guid.NewGuid(), action, before, after);

    [Fact]
    public void Fills_loans_and_assignments_read_in_plain_words()
    {
        var keg = Guid.NewGuid();
        var brew = Guid.NewGuid();
        var tap = Guid.NewGuid();
        var fill = Guid.NewGuid();
        var names = new HistoryNames(
            new Dictionary<Guid, string> { [keg] = "Keg 07" }, new Dictionary<Guid, string> { [tap] = "Tap 2" },
            new Dictionary<Guid, string> { [brew] = "Winter Stout" }, new Dictionary<Guid, (string, string)> { [fill] = ("Keg 07", "Winter Stout") });

        var filled = new JsonObject { ["keg_id"] = keg.ToString(), ["brew_id"] = brew.ToString(), ["status"] = "filled" };
        HistorySummary.Build(Row("CreateFill", "keg_fill", "create", null, filled), null, names).ShouldBe("Filled Keg 07 with Winter Stout");

        var planned = new JsonObject { ["keg_id"] = keg.ToString(), ["label"] = "House Pale", ["status"] = "planned" };
        HistorySummary.Build(Row("CreateFill", "keg_fill", "create", null, planned), null, names).ShouldBe("Planned House Pale for Keg 07");
        HistorySummary.Build(Row("EmptyFill", "keg_fill", "update", filled, filled), null, names).ShouldBe("Marked Keg 07 (Winter Stout) empty");

        var loan = new JsonObject { ["keg_id"] = keg.ToString(), ["borrower"] = "Sam" };
        HistorySummary.Build(Row("LoanKeg", "keg_loan", "create", null, loan), null, names).ShouldBe("Loaned Keg 07 to Sam");
        HistorySummary.Build(Row("ReturnLoan", "keg_loan", "update", loan, loan), null, names).ShouldBe("Sam returned Keg 07");

        var open = new JsonObject { ["tap_id"] = tap.ToString(), ["keg_fill_id"] = fill.ToString(), ["to_at"] = null };
        var closed = new JsonObject { ["tap_id"] = tap.ToString(), ["keg_fill_id"] = fill.ToString(), ["to_at"] = "2026-11-18T10:00:00.000000Z" };
        HistorySummary.Build(Row("AssignKegToTap", "tap_assignment", "create", null, open), null, names).ShouldBe("Put Winter Stout (Keg 07) on Tap 2");
        HistorySummary.Build(Row("ClearTap", "tap_assignment", "update", open, closed), null, names).ShouldBe("Took Keg 07 off Tap 2");

        var item = new JsonObject { ["tap_id"] = tap.ToString(), ["brew_id"] = brew.ToString() };
        HistorySummary.Build(Row("AssignKegToTap", "tap_queue_item", "delete", item, null), null, names).ShouldBe("Winter Stout left the queue of Tap 2 (it is on tap)");
        HistorySummary.Build(Row("AddQueueItem", "tap_queue_item", "create", null, item), null, names).ShouldBe("Queued Winter Stout on Tap 2");
    }

    [Fact]
    public void Kegs_taps_locations_and_types_read_in_plain_words()
    {
        var named = (string name) => new JsonObject { ["name"] = name };
        HistorySummary.Build(Row("CreateKeg", "keg", "create", null, named("Keg 07"))).ShouldBe("Added keg Keg 07");
        HistorySummary.Build(Row("RetireKeg", "keg", "retire", named("Keg 07"), named("Keg 07"))).ShouldBe("Retired keg Keg 07");
        HistorySummary.Build(Row("CreateTap", "tap", "create", null, named("Tap 1"))).ShouldBe("Added tap Tap 1");
        HistorySummary.Build(Row("RetireTap", "tap", "retire", named("Tap 1"), named("Tap 1"))).ShouldBe("Retired tap Tap 1");
        HistorySummary.Build(Row("CreateLookup", "tap_location", "create", null, named("Kitchen"))).ShouldBe("Added tap location Kitchen");
        HistorySummary.Build(Row("RetireLookup", "tap_type", "retire", named("Beer engine"), named("Beer engine"))).ShouldBe("Retired tap type Beer engine");
    }
}
