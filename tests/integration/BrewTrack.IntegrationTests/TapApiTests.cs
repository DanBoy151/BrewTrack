using System.Net;
using System.Text.Json;
using BrewTrack.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BrewTrack.IntegrationTests;

/// <summary>Tap locations and types, taps, what is on them and their queues, through the real API and database.</summary>
[Collection(PostgresCollection.Name)]
public class TapApiTests(PostgresFixture postgres) : KegApiTestBase(postgres)
{
    private async Task<Reply> FilledKegAsync(string keg, string beer, Guid? brewId = null)
    {
        var k = await CreateKegAsync(keg);
        return await CreateFillAsync(k.Id, brewId is null ? beer : null, brewId, status: "filled");
    }

    // ---- Locations and types ----------------------------------------------------------------------------------

    [Fact]
    public async Task The_four_standard_tap_types_are_there_from_the_start()
    {
        (await GetJsonAsync("/api/tap-types")).EnumerateArray().Select(t => Str(t, "name")).ShouldBe(
            ["Normal", "Side pour", "Beer engine", "Flow control"]);
        (await GetJsonAsync("/api/tap-locations")).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Locations_and_types_can_be_added_renamed_and_ordered_and_names_are_unique_among_active()
    {
        var kitchen = await CreateLocationAsync("Kitchen");
        var garage = await CreateLocationAsync("Garage");
        (await AuditOfAsync(kitchen.CommandId)).ShouldBe([("tap_location", "create")]);

        var clash = await PostAsync("/api/tap-locations", new { name = "KITCHEN" });
        clash.Status.ShouldBe(HttpStatusCode.Conflict);
        clash.Code.ShouldBe("LOCATION_NAME_TAKEN");
        (await PostAsync("/api/tap-types", new { name = "normal" })).Code.ShouldBe("TYPE_NAME_TAKEN");

        var renamed = await SendAsync(HttpMethod.Put, $"/api/tap-locations/{garage.Id}", new { name = "Garage fridge", version = garage.Version });
        Str(renamed.Data, "name").ShouldBe("Garage fridge");

        (await SendAsync(HttpMethod.Put, "/api/tap-locations/order", new { ids = new[] { garage.Id, kitchen.Id } })).Status.ShouldBe(HttpStatusCode.OK);
        (await GetJsonAsync("/api/tap-locations")).EnumerateArray().Select(l => Str(l, "name")).ShouldBe(["Garage fridge", "Kitchen"]);
    }

    [Fact]
    public async Task Retiring_a_location_or_type_that_taps_use_warns_and_the_taps_keep_it()
    {
        var (location, tap) = await OneTapAsync();
        var type = await CreateTypeAsync("Nitro");
        await CreateTapAsync("Tap 2", location.Id, type.Id);

        var retiredLocation = await PostAsync($"/api/tap-locations/{location.Id}/retire", new { version = location.Version });
        retiredLocation.WarningCodes.ShouldBe(["LOCATION_IN_USE"]);
        var retiredType = await PostAsync($"/api/tap-types/{type.Id}/retire", new { version = type.Version });
        retiredType.WarningCodes.ShouldBe(["TYPE_IN_USE"]);

        var taps = await GetJsonAsync("/api/taps");
        taps.EnumerateArray().Select(t => Str(t, "locationName")).ShouldBe(["Kitchen", "Kitchen"]);
        tap.Status.ShouldBe(HttpStatusCode.Created);

        // A retired location takes no new taps, and shows on the board only while taps still use it.
        (await PostAsync("/api/taps", new { name = "Tap 3", locationId = location.Id, typeId = await TypeIdAsync() })).Code.ShouldBe("LOCATION_RETIRED");
        (await BoardAsync()).GetProperty("locations").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task A_retired_location_with_no_taps_is_hidden_from_the_board_and_can_be_restored()
    {
        var location = await CreateLocationAsync("Shed");
        var retired = await PostAsync($"/api/tap-locations/{location.Id}/retire", new { version = location.Version });
        retired.Warnings.ShouldBeEmpty();
        (await BoardAsync()).GetProperty("locations").GetArrayLength().ShouldBe(0);

        var restored = await PostAsync($"/api/tap-locations/{location.Id}/restore", new { version = Str(retired.Data, "version") });
        restored.Status.ShouldBe(HttpStatusCode.OK);
        (await BoardAsync()).GetProperty("locations").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task A_location_gets_a_default_colour_each_which_can_be_changed_and_shows_on_the_board()
    {
        var kitchen = await CreateLocationAsync("Kitchen");
        var garage = await CreateLocationAsync("Garage");
        var colours = (await GetJsonAsync("/api/tap-locations")).EnumerateArray().Select(l => Str(l, "colour")).ToList();
        colours.Count.ShouldBe(2);
        colours.Distinct().Count().ShouldBe(2);   // each location starts with its own colour
        colours.ShouldAllBe(c => c.StartsWith('#') && c.Length == 7);

        var changed = await SendAsync(HttpMethod.Put, $"/api/tap-locations/{kitchen.Id}", new { name = "Kitchen", colour = "#112233", version = kitchen.Version });
        changed.Status.ShouldBe(HttpStatusCode.OK);
        Str(changed.Data, "colour").ShouldBe("#112233");

        var bad = await SendAsync(HttpMethod.Put, $"/api/tap-locations/{garage.Id}", new { name = "Garage", colour = "red", version = garage.Version });
        bad.Code.ShouldBe("VALIDATION_FAILED");

        var tapType = await TypeIdAsync();
        await CreateTapAsync("Tap 1", kitchen.Id);
        var board = (await BoardAsync()).GetProperty("locations").EnumerateArray().First(l => Str(l, "name") == "Kitchen");
        Str(board, "colour").ShouldBe("#112233");
        tapType.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task A_new_location_can_be_given_its_own_colour_and_a_name_only_edit_keeps_the_colour()
    {
        var created = await PostAsync("/api/tap-locations", new { name = "Cellar", colour = "#aabbcc" });
        Str(created.Data, "colour").ShouldBe("#AABBCC");

        var renamed = await SendAsync(HttpMethod.Put, $"/api/tap-locations/{Str(created.Data, "id")}", new { name = "Wine cellar", version = Str(created.Data, "version") });
        Str(renamed.Data, "name").ShouldBe("Wine cellar");
        Str(renamed.Data, "colour").ShouldBe("#AABBCC");
    }

    // ---- Taps -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_tap_needs_an_active_location_and_type_and_a_unique_name()
    {
        var location = await CreateLocationAsync();
        await CreateTapAsync("Tap 1", location.Id);

        (await PostAsync("/api/taps", new { name = "tap 1", locationId = location.Id, typeId = await TypeIdAsync() })).Code.ShouldBe("TAP_NAME_TAKEN");
        (await PostAsync("/api/taps", new { name = "Tap 2", locationId = Guid.NewGuid(), typeId = await TypeIdAsync() })).Status.ShouldBe(HttpStatusCode.NotFound);
        (await PostAsync("/api/taps", new { name = "", locationId = location.Id, typeId = await TypeIdAsync() })).Code.ShouldBe("VALIDATION_FAILED");
    }

    [Fact]
    public async Task A_tap_is_identified_by_its_name_and_location_together()
    {
        var kitchen = await CreateLocationAsync("Kitchen");
        var garage = await CreateLocationAsync("Garage");
        await CreateTapAsync("Tap 1", kitchen.Id);

        // The same name is fine in another location, and still refused in the same one.
        (await PostAsync("/api/taps", new { name = "Tap 1", locationId = garage.Id, typeId = await TypeIdAsync() })).Status.ShouldBe(HttpStatusCode.Created);
        (await PostAsync("/api/taps", new { name = "Tap 1", locationId = kitchen.Id, typeId = await TypeIdAsync() })).Code.ShouldBe("TAP_NAME_TAKEN");
    }

    [Fact]
    public async Task Taps_can_be_edited_with_a_version_check_and_moved_to_another_location()
    {
        var kitchen = await CreateLocationAsync("Kitchen");
        var garage = await CreateLocationAsync("Garage");
        var tap = await CreateTapAsync("Tap 1", kitchen.Id);

        var moved = await SendAsync(HttpMethod.Put, $"/api/taps/{tap.Id}",
            new { name = "Tap One", locationId = garage.Id, typeId = await TypeIdAsync("Side pour"), version = tap.Version });
        Str(moved.Data, "locationName").ShouldBe("Garage");
        Str(moved.Data, "typeName").ShouldBe("Side pour");

        var stale = await SendAsync(HttpMethod.Put, $"/api/taps/{tap.Id}",
            new { name = "Again", locationId = garage.Id, typeId = await TypeIdAsync(), version = tap.Version });
        stale.Status.ShouldBe(HttpStatusCode.Conflict);
        stale.Code.ShouldBe("CONCURRENCY_CONFLICT");
    }

    [Fact]
    public async Task Reordering_taps_can_move_them_between_locations_and_must_list_every_active_tap()
    {
        var kitchen = await CreateLocationAsync("Kitchen");
        var garage = await CreateLocationAsync("Garage");
        var t1 = await CreateTapAsync("Tap 1", kitchen.Id);
        var t2 = await CreateTapAsync("Tap 2", kitchen.Id);
        var t3 = await CreateTapAsync("Tap 3", garage.Id);

        var reorder = await SendAsync(HttpMethod.Put, "/api/taps/order", new
        {
            items = new[] { new { id = t2.Id, locationId = kitchen.Id }, new { id = t3.Id, locationId = kitchen.Id }, new { id = t1.Id, locationId = garage.Id } },
        });
        reorder.Status.ShouldBe(HttpStatusCode.OK, reorder.Body.GetRawText());

        var board = await BoardAsync();
        var locations = board.GetProperty("locations").EnumerateArray().ToDictionary(l => Str(l, "name"));
        locations["Kitchen"].GetProperty("taps").EnumerateArray().Select(t => Str(t.GetProperty("tap"), "name")).ShouldBe(["Tap 2", "Tap 3"]);
        locations["Garage"].GetProperty("taps").EnumerateArray().Select(t => Str(t.GetProperty("tap"), "name")).ShouldBe(["Tap 1"]);

        (await SendAsync(HttpMethod.Put, "/api/taps/order", new { items = new[] { new { id = t1.Id, locationId = garage.Id } } })).Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---- Putting kegs on taps ---------------------------------------------------------------------------------

    [Fact]
    public async Task Assigning_a_keg_puts_it_on_the_tap_and_the_board_shows_the_beer()
    {
        var brew = await CreateBrewAsync("Winter Stout", colour: "#5B3A2E");
        var fill = await FilledKegAsync("Keg 07", "", brew.Id);
        var (_, tap) = await OneTapAsync("Tap 1");

        var assigned = await AssignAsync(tap.Id, fill.Id);

        assigned.Status.ShouldBe(HttpStatusCode.OK, assigned.Body.GetRawText());
        assigned.Data.GetProperty("endedAssignment").ValueKind.ShouldBe(JsonValueKind.Null);
        assigned.Data.GetProperty("newAssignment").GetProperty("toAt").ValueKind.ShouldBe(JsonValueKind.Null);
        (await AuditOfAsync(assigned.CommandId)).ShouldBe([("tap_assignment", "create")]);

        var current = BoardTap(await BoardAsync(), "Tap 1").GetProperty("current");
        Str(current.GetProperty("beer"), "name").ShouldBe("Winter Stout");
        Str(current.GetProperty("beer"), "colour").ShouldBe("#5B3A2E");
        Str(current.GetProperty("kegFill"), "kegName").ShouldBe("Keg 07");
        current.GetProperty("volumeRemainingL").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task A_tap_with_nothing_on_it_has_no_current_beer()
    {
        await OneTapAsync("Tap 1");

        BoardTap(await BoardAsync(), "Tap 1").GetProperty("current").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Assigning_another_keg_replaces_the_first_in_one_command_and_keeps_both_in_the_history()
    {
        var first = await FilledKegAsync("Keg 01", "Stout");
        var second = await FilledKegAsync("Keg 02", "Pale");
        var (_, tap) = await OneTapAsync();
        await AssignAsync(tap.Id, first.Id);
        Clock.Advance(TimeSpan.FromHours(2));

        var swap = await AssignAsync(tap.Id, second.Id);

        swap.Data.GetProperty("endedAssignment").GetProperty("kegFillId").GetGuid().ShouldBe(first.Id);
        swap.Data.GetProperty("newAssignment").GetProperty("kegFillId").GetGuid().ShouldBe(second.Id);
        (await AuditOfAsync(swap.CommandId)).ShouldBe([("tap_assignment", "update"), ("tap_assignment", "create")]);

        var history = await GetJsonAsync($"/api/taps/{tap.Id}/history");
        history.EnumerateArray().Select(h => Str(h, "beer")).ShouldBe(["Pale", "Stout"]);   // newest first
        history[0].GetProperty("toAt").ValueKind.ShouldBe(JsonValueKind.Null);
        history[1].GetProperty("toAt").ValueKind.ShouldNotBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Replace_false_makes_a_swap_an_error_so_the_client_can_ask_first()
    {
        var first = await FilledKegAsync("Keg 01", "Stout");
        var second = await FilledKegAsync("Keg 02", "Pale");
        var (_, tap) = await OneTapAsync();
        await AssignAsync(tap.Id, first.Id);

        var reply = await AssignAsync(tap.Id, second.Id, replace: false);

        reply.Status.ShouldBe(HttpStatusCode.Conflict);
        reply.Code.ShouldBe("TAP_ALREADY_HAS_KEG");
        BoardTap(await BoardAsync(), "Tap 1").GetProperty("current").GetProperty("kegFill").GetProperty("id").GetGuid().ShouldBe(first.Id);
    }

    [Fact]
    public async Task Assigning_the_keg_that_is_already_on_the_tap_changes_nothing()
    {
        var fill = await FilledKegAsync("Keg 01", "Stout");
        var (_, tap) = await OneTapAsync();
        await AssignAsync(tap.Id, fill.Id);

        var again = await AssignAsync(tap.Id, fill.Id);

        again.Status.ShouldBe(HttpStatusCode.OK);
        (await AuditOfAsync(again.CommandId)).ShouldBeEmpty();
        (await GetJsonAsync($"/api/taps/{tap.Id}/history")).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task A_keg_on_one_tap_cannot_go_on_another_unless_the_client_asks_to_move_it()
    {
        var fill = await FilledKegAsync("Keg 01", "Stout");
        var location = await CreateLocationAsync();
        var one = await CreateTapAsync("Tap 1", location.Id);
        var two = await CreateTapAsync("Tap 2", location.Id);
        await AssignAsync(one.Id, fill.Id);

        var refused = await AssignAsync(two.Id, fill.Id);
        refused.Status.ShouldBe(HttpStatusCode.Conflict);
        refused.Code.ShouldBe("FILL_ALREADY_ON_TAP");
        refused.Body.GetProperty("detail").GetString()!.ShouldContain("Tap 1");
        Str(refused.Body.GetProperty("current"), "tapName").ShouldBe("Tap 1");

        var moved = await AssignAsync(two.Id, fill.Id, moveFromTap: true);

        moved.Status.ShouldBe(HttpStatusCode.OK);
        moved.Data.GetProperty("endedOnOtherTap").GetProperty("tapId").GetGuid().ShouldBe(one.Id);
        var board = await BoardAsync();
        BoardTap(board, "Tap 1").GetProperty("current").ValueKind.ShouldBe(JsonValueKind.Null);
        BoardTap(board, "Tap 2").GetProperty("current").ValueKind.ShouldNotBe(JsonValueKind.Null);
        (await AuditOfAsync(moved.CommandId)).ShouldBe([("tap_assignment", "update"), ("tap_assignment", "create")]);
    }

    [Fact]
    public async Task Assigning_to_a_retired_tap_is_refused()
    {
        var fill = await FilledKegAsync("Keg 01", "Stout");
        var (_, tap) = await OneTapAsync();
        await PostAsync($"/api/taps/{tap.Id}/retire", new { version = tap.Version });

        var reply = await AssignAsync(tap.Id, fill.Id);

        reply.Status.ShouldBe(HttpStatusCode.Conflict);
        reply.Code.ShouldBe("TAP_RETIRED");
    }

    [Fact]
    public async Task Assigning_an_unknown_fill_is_a_404_and_a_time_before_the_current_keg_went_on_is_a_400()
    {
        var first = await FilledKegAsync("Keg 01", "Stout");
        var second = await FilledKegAsync("Keg 02", "Pale");
        var (_, tap) = await OneTapAsync();
        (await AssignAsync(tap.Id, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);

        await AssignAsync(tap.Id, first.Id);
        var early = await AssignAsync(tap.Id, second.Id, at: Clock.UtcNow.AddDays(-1));
        early.Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Clearing_a_tap_ends_the_assignment_and_clearing_an_empty_tap_does_nothing()
    {
        var fill = await FilledKegAsync("Keg 01", "Stout");
        var (_, tap) = await OneTapAsync();
        await AssignAsync(tap.Id, fill.Id);

        var cleared = await PostAsync($"/api/taps/{tap.Id}/clear", new { });
        cleared.Data.GetProperty("endedAssignment").GetProperty("toAt").ValueKind.ShouldNotBe(JsonValueKind.Null);
        BoardTap(await BoardAsync(), "Tap 1").GetProperty("current").ValueKind.ShouldBe(JsonValueKind.Null);

        var nothing = await PostAsync($"/api/taps/{tap.Id}/clear", new { });
        nothing.Data.GetProperty("endedAssignment").ValueKind.ShouldBe(JsonValueKind.Null);
        (await AuditOfAsync(nothing.CommandId)).ShouldBeEmpty();
    }

    // ---- Queue ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Queue_items_are_added_at_the_end_or_at_a_position_and_numbered_from_one()
    {
        var (_, tap) = await OneTapAsync();
        var a = await CreateBrewAsync("A");
        var b = await CreateBrewAsync("B");
        var c = await CreateBrewAsync("C");
        await QueueAddAsync(tap.Id, a.Id);
        await QueueAddAsync(tap.Id, b.Id);
        var inserted = await QueueAddAsync(tap.Id, c.Id, position: 1);

        inserted.Status.ShouldBe(HttpStatusCode.Created, inserted.Body.GetRawText());
        var queue = await QueueAsync(tap.Id);
        queue.EnumerateArray().Select(i => Str(i, "beerName")).ShouldBe(["C", "A", "B"]);
        queue.EnumerateArray().Select(i => i.GetProperty("sortOrder").GetInt32()).ShouldBe([1, 2, 3]);
    }

    [Fact]
    public async Task The_same_brew_can_be_queued_on_several_taps_and_more_than_once()
    {
        var location = await CreateLocationAsync();
        var one = await CreateTapAsync("Tap 1", location.Id);
        var two = await CreateTapAsync("Tap 2", location.Id);
        var brew = await CreateBrewAsync("IPA");

        (await QueueAddAsync(one.Id, brew.Id)).Status.ShouldBe(HttpStatusCode.Created);
        (await QueueAddAsync(one.Id, brew.Id)).Status.ShouldBe(HttpStatusCode.Created);
        (await QueueAddAsync(two.Id, brew.Id)).Status.ShouldBe(HttpStatusCode.Created);
        (await QueueAsync(one.Id)).GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task A_queued_brew_must_exist_and_a_named_fill_must_be_of_that_brew()
    {
        var (_, tap) = await OneTapAsync();
        var brew = await CreateBrewAsync("IPA");
        var other = await FilledKegAsync("Keg 01", "Unrelated");

        (await QueueAddAsync(tap.Id, Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);
        var mismatch = await QueueAddAsync(tap.Id, brew.Id, kegFillId: other.Id);
        mismatch.Status.ShouldBe(HttpStatusCode.BadRequest);
        mismatch.Code.ShouldBe("VALIDATION_FAILED");
        (await QueueAsync(tap.Id)).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task A_queue_can_be_reordered_with_a_complete_list_and_the_order_is_kept()
    {
        var (_, tap) = await OneTapAsync();
        var ids = new List<Guid>();
        foreach (var name in new[] { "A", "B", "C" }) ids.Add((await QueueAddAsync(tap.Id, (await CreateBrewAsync(name)).Id)).Id);

        var reorder = await SendAsync(HttpMethod.Put, $"/api/taps/{tap.Id}/queue/order", new { itemIds = new[] { ids[2], ids[0], ids[1] } });

        reorder.Status.ShouldBe(HttpStatusCode.OK);
        (await QueueAsync(tap.Id)).EnumerateArray().Select(i => Str(i, "beerName")).ShouldBe(["C", "A", "B"]);
        (await QueueAsync(tap.Id)).EnumerateArray().Select(i => i.GetProperty("sortOrder").GetInt32()).ShouldBe([1, 2, 3]);

        var incomplete = await SendAsync(HttpMethod.Put, $"/api/taps/{tap.Id}/queue/order", new { itemIds = new[] { ids[0] } });
        incomplete.Status.ShouldBe(HttpStatusCode.BadRequest);
        (await UndoAsync(reorder.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        (await QueueAsync(tap.Id)).EnumerateArray().Select(i => Str(i, "beerName")).ShouldBe(["A", "B", "C"]);
    }

    [Fact]
    public async Task Queue_items_can_be_edited_moved_to_another_tap_and_removed()
    {
        var location = await CreateLocationAsync();
        var one = await CreateTapAsync("Tap 1", location.Id);
        var two = await CreateTapAsync("Tap 2", location.Id);
        var item = await QueueAddAsync(one.Id, (await CreateBrewAsync("IPA")).Id);

        var edited = await SendAsync(HttpMethod.Put, $"/api/tap-queue-items/{item.Id}",
            new { indicativeDate = "2026-12-10", notes = "for Xmas", tapId = two.Id, version = item.Version });
        edited.Status.ShouldBe(HttpStatusCode.OK, edited.Body.GetRawText());
        Str(edited.Data, "indicativeDate").ShouldBe("2026-12-10");
        (await QueueAsync(one.Id)).GetArrayLength().ShouldBe(0);
        (await QueueAsync(two.Id)).GetArrayLength().ShouldBe(1);

        var stale = await SendAsync(HttpMethod.Delete, $"/api/tap-queue-items/{item.Id}?version={item.Version}");
        stale.Status.ShouldBe(HttpStatusCode.Conflict);
        var removed = await SendAsync(HttpMethod.Delete, $"/api/tap-queue-items/{item.Id}?version={edited.Version}");
        removed.Status.ShouldBe(HttpStatusCode.OK);
        (await QueueAsync(two.Id)).GetArrayLength().ShouldBe(0);

        (await UndoAsync(removed.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        (await QueueAsync(two.Id)).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task Queue_items_show_whether_the_beer_is_planned_fermenting_ready_or_unscheduled()
    {
        var (_, tap) = await OneTapAsync();
        var fermenter = await CreateFermenterAsync();
        var planned = await CreateBrewAsync("Planned", fermenter.Id, "2026-11-30", 2);
        var fermenting = await CreateBrewAsync("Fermenting", fermenter.Id, "2026-11-09", 3);
        var ready = await CreateBrewAsync("Ready", fermenter.Id, "2026-10-12", 2);
        var floating = await CreateBrewAsync("Floating");
        foreach (var brew in new[] { planned, fermenting, ready, floating }) await QueueAddAsync(tap.Id, brew.Id);

        var states = (await QueueAsync(tap.Id)).EnumerateArray().ToDictionary(i => Str(i, "beerName"), i => Str(i, "brewState"));

        states.ShouldBe(new Dictionary<string, string>
        {
            ["Planned"] = "planned", ["Fermenting"] = "fermenting", ["Ready"] = "ready", ["Floating"] = "unscheduled",
        });
        BoardTap(await BoardAsync(), "Tap 1").GetProperty("queue").GetArrayLength().ShouldBe(4);
    }

    [Fact]
    public async Task Assigning_the_first_queued_beer_fulfils_that_queue_item_in_the_same_command()
    {
        var brew = await CreateBrewAsync("Winter Stout");
        var (_, tap) = await OneTapAsync();
        var item = await QueueAddAsync(tap.Id, brew.Id);
        await QueueAddAsync(tap.Id, (await CreateBrewAsync("IPA")).Id);
        var fill = await FilledKegAsync("Keg 01", "", brew.Id);

        var assigned = await AssignAsync(tap.Id, fill.Id);

        assigned.Data.GetProperty("consumedQueueItemId").GetGuid().ShouldBe(item.Id);
        (await AuditOfAsync(assigned.CommandId)).ShouldBe([("tap_assignment", "create"), ("tap_queue_item", "delete")]);
        (await QueueAsync(tap.Id)).EnumerateArray().Select(i => Str(i, "beerName")).ShouldBe(["IPA"]);

        // Undo brings the keg off, and puts the item back at the front.
        (await UndoAsync(assigned.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        (await QueueAsync(tap.Id)).EnumerateArray().Select(i => Str(i, "beerName")).ShouldBe(["Winter Stout", "IPA"]);
        BoardTap(await BoardAsync(), "Tap 1").GetProperty("current").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task A_beer_that_is_not_first_in_the_queue_is_not_taken_off_it()
    {
        var brew = await CreateBrewAsync("IPA");
        var (_, tap) = await OneTapAsync();
        await QueueAddAsync(tap.Id, (await CreateBrewAsync("Stout")).Id);
        await QueueAddAsync(tap.Id, brew.Id);
        var fill = await FilledKegAsync("Keg 01", "", brew.Id);

        var assigned = await AssignAsync(tap.Id, fill.Id);

        assigned.Data.GetProperty("consumedQueueItemId").ValueKind.ShouldBe(JsonValueKind.Null);
        (await QueueAsync(tap.Id)).GetArrayLength().ShouldBe(2);
    }

    // ---- Retiring a tap ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Retiring_a_tap_ends_its_assignment_and_removes_its_queue_in_one_command_and_keeps_the_history()
    {
        var fill = await FilledKegAsync("Keg 01", "Stout");
        var (_, tap) = await OneTapAsync();
        await AssignAsync(tap.Id, fill.Id);
        await QueueAddAsync(tap.Id, (await CreateBrewAsync("IPA")).Id);
        await QueueAddAsync(tap.Id, (await CreateBrewAsync("Lager")).Id);
        Clock.Advance(TimeSpan.FromHours(1));

        var retired = await PostAsync($"/api/taps/{tap.Id}/retire", new { version = tap.Version });

        retired.Status.ShouldBe(HttpStatusCode.OK, retired.Body.GetRawText());
        (await AuditOfAsync(retired.CommandId)).ShouldBe(
            [("tap_assignment", "update"), ("tap_queue_item", "delete"), ("tap_queue_item", "delete"), ("tap", "retire")]);
        await using var db = Factory.NewDb();
        (await db.TapAssignments.CountAsync(x => x.ToAt == null)).ShouldBe(0);
        (await db.TapQueueItems.CountAsync()).ShouldBe(0);
        (await db.TapAssignments.CountAsync()).ShouldBe(1);   // the history stays
        (await GetJsonAsync($"/api/taps/{tap.Id}/history")).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task A_retire_with_a_stale_version_changes_none_of_it()
    {
        var fill = await FilledKegAsync("Keg 01", "Stout");
        var (_, tap) = await OneTapAsync();
        await AssignAsync(tap.Id, fill.Id);
        await QueueAddAsync(tap.Id, (await CreateBrewAsync("IPA")).Id);

        var stale = await PostAsync($"/api/taps/{tap.Id}/retire", new { version = "1" });

        stale.Status.ShouldBe(HttpStatusCode.Conflict);
        await using var db = Factory.NewDb();
        (await db.TapAssignments.CountAsync(x => x.ToAt == null)).ShouldBe(1);
        (await db.TapQueueItems.CountAsync()).ShouldBe(1);
        (await db.Taps.SingleAsync()).RetiredAt.ShouldBeNull();
    }

    [Fact]
    public async Task Undoing_a_tap_retirement_puts_the_keg_back_on_and_the_queue_back_in_order()
    {
        var fill = await FilledKegAsync("Keg 01", "Stout");
        var (_, tap) = await OneTapAsync();
        await AssignAsync(tap.Id, fill.Id);
        await QueueAddAsync(tap.Id, (await CreateBrewAsync("IPA")).Id);
        await QueueAddAsync(tap.Id, (await CreateBrewAsync("Lager")).Id);
        var retired = await PostAsync($"/api/taps/{tap.Id}/retire", new { version = tap.Version });

        (await UndoAsync(retired.CommandId)).Status.ShouldBe(HttpStatusCode.OK);

        var board = BoardTap(await BoardAsync(), "Tap 1");
        Str(board.GetProperty("current").GetProperty("beer"), "name").ShouldBe("Stout");
        board.GetProperty("queue").EnumerateArray().Select(i => Str(i, "beerName")).ShouldBe(["IPA", "Lager"]);
    }

    [Fact]
    public async Task Undoing_a_retirement_is_refused_when_the_keg_has_gone_on_another_tap_since()
    {
        var fill = await FilledKegAsync("Keg 01", "Stout");
        var location = await CreateLocationAsync();
        var one = await CreateTapAsync("Tap 1", location.Id);
        var two = await CreateTapAsync("Tap 2", location.Id);
        await AssignAsync(one.Id, fill.Id);
        var retired = await PostAsync($"/api/taps/{one.Id}/retire", new { version = one.Version });
        await AssignAsync(two.Id, fill.Id);

        var undo = await UndoAsync(retired.CommandId);

        undo.Status.ShouldBe(HttpStatusCode.Conflict);
        undo.Code.ShouldBe("UNDO_CONFLICT");
        await using var db = Factory.NewDb();
        (await db.Taps.SingleAsync(x => x.Id == one.Id)).RetiredAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_retired_tap_can_be_restored_and_the_name_must_still_be_free()
    {
        var (location, tap) = await OneTapAsync("Tap 1");
        var retired = await PostAsync($"/api/taps/{tap.Id}/retire", new { version = tap.Version });
        await CreateTapAsync("Tap 1", location.Id);

        var restore = await PostAsync($"/api/taps/{tap.Id}/restore", new { version = Str(retired.Data, "version") });

        restore.Status.ShouldBe(HttpStatusCode.Conflict);
        restore.Code.ShouldBe("TAP_NAME_TAKEN");
    }

    [Fact]
    public async Task Undo_of_an_assignment_is_refused_after_the_tap_changed_again()
    {
        var first = await FilledKegAsync("Keg 01", "Stout");
        var second = await FilledKegAsync("Keg 02", "Pale");
        var (_, tap) = await OneTapAsync();
        var one = await AssignAsync(tap.Id, first.Id);
        await AssignAsync(tap.Id, second.Id);

        var undo = await UndoAsync(one.CommandId);

        undo.Status.ShouldBe(HttpStatusCode.Conflict);
        undo.Code.ShouldBe("UNDO_CONFLICT");
    }

    [Fact]
    public async Task The_history_describes_tap_actions_in_plain_words()
    {
        var fill = await FilledKegAsync("Keg 07", "Winter Stout");
        var (_, tap) = await OneTapAsync("Tap 2");
        await AssignAsync(tap.Id, fill.Id);
        await PostAsync($"/api/taps/{tap.Id}/clear", new { });

        var summaries = (await GetJsonAsync("/api/history")).GetProperty("items").EnumerateArray().Select(i => Str(i, "summary")).ToList();

        summaries.Take(2).ShouldBe(["Took Keg 07 off Tap 2", "Put Winter Stout (Keg 07) on Tap 2"]);
        summaries.ShouldContain("Added tap Tap 2");
        summaries.ShouldContain("Added tap location Kitchen");
    }
}
