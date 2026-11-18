using System.Net;
using System.Text.Json;
using BrewTrack.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BrewTrack.IntegrationTests;

[Collection(PostgresCollection.Name)]
public class FermenterApiTests(PostgresFixture postgres) : BrewApiTestBase(postgres)
{
    [Fact]
    public async Task Creating_a_fermenter_returns_201_the_envelope_and_one_audit_row()
    {
        var reply = await CreateFermenterAsync("Conical 1", "conical", 60, pressure: true, temp: true);

        reply.WarningCodes.ShouldBeEmpty();
        Str(reply.Data, "name").ShouldBe("Conical 1");
        reply.Data.GetProperty("capacityL").GetDecimal().ShouldBe(60m);
        reply.Data.GetProperty("pressureCapable").GetBoolean().ShouldBeTrue();
        reply.Data.GetProperty("retiredAt").ValueKind.ShouldBe(JsonValueKind.Null);

        await using var db = Factory.NewDb();
        var audit = await db.AuditLog.SingleAsync(x => x.CommandId == reply.CommandId);
        (audit.EntityType, audit.Action, audit.Command, audit.Before).ShouldBe(("fermenter", "create", "CreateFermenter", null));
        audit.After.ShouldNotBeNull();
    }

    [Fact]
    public async Task New_fermenters_go_last_in_the_order()
    {
        await CreateFermenterAsync("A");
        await CreateFermenterAsync("B");
        await CreateFermenterAsync("C");

        var list = await GetJsonAsync("/api/fermenters");

        list.EnumerateArray().Select(f => Str(f, "name")).ShouldBe(["A", "B", "C"]);
        list.EnumerateArray().Select(f => f.GetProperty("sortOrder").GetInt32()).ShouldBe([0, 1, 2]);
    }

    [Fact]
    public async Task A_fermenter_needs_a_name_a_type_and_a_positive_capacity()
    {
        var reply = await PostAsync("/api/fermenters", new { name = "", type = "", capacityL = 0, pressureCapable = false, tempControlled = false });

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        reply.Code.ShouldBe("VALIDATION_FAILED");
        reply.Body.GetProperty("errors").EnumerateObject().Select(p => p.Name).ShouldBe(["name", "type", "capacityL"], ignoreOrder: true);
    }

    [Fact]
    public async Task An_unknown_property_is_rejected_so_typos_do_not_silently_do_nothing()
    {
        var reply = await PostAsync("/api/fermenters", new { name = "A", type = "t", capacityL = 5, pressureCapable = false, tempControlled = false, colour = "red" });

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_name_must_be_unique_among_active_fermenters_ignoring_case()
    {
        await CreateFermenterAsync("Conical 1");

        var reply = await PostAsync("/api/fermenters", new { name = "conical 1", type = "conical", capacityL = 30, pressureCapable = false, tempControlled = false });

        reply.Status.ShouldBe(HttpStatusCode.Conflict);
        reply.Code.ShouldBe("FERMENTER_NAME_TAKEN");
    }

    [Fact]
    public async Task A_retired_fermenters_name_can_be_reused_but_then_it_cannot_be_restored_while_the_name_is_taken()
    {
        var old = await CreateFermenterAsync("Conical 1");
        (await PostAsync($"/api/fermenters/{old.Id}/retire", new { version = old.Version })).Status.ShouldBe(HttpStatusCode.OK);

        await CreateFermenterAsync("Conical 1");   // allowed, the old one is retired
        var current = await FermenterAsync(old.Id);
        var restore = await PostAsync($"/api/fermenters/{old.Id}/restore", new { version = Str(current, "version") });

        restore.Status.ShouldBe(HttpStatusCode.Conflict);
        restore.Code.ShouldBe("FERMENTER_NAME_TAKEN");
    }

    [Fact]
    public async Task The_database_itself_enforces_unique_active_names()
    {
        await CreateFermenterAsync("Bucket A");
        await using var db = Factory.NewDb();

        db.Fermenters.Add(new Api.Brews.FermenterRow
        {
            Id = Guid.NewGuid(), Name = "BUCKET a", Type = "bucket", CapacityL = 10, CreatedAt = Clock.UtcNow, UpdatedAt = Clock.UtcNow,
        });

        var ex = await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        ex.InnerException!.Message.ShouldContain("ux_fermenter_name_active");
    }

    [Fact]
    public async Task The_database_rejects_a_zero_capacity()
    {
        await using var db = Factory.NewDb();
        db.Fermenters.Add(new Api.Brews.FermenterRow
        {
            Id = Guid.NewGuid(), Name = "Zero", Type = "t", CapacityL = 0, CreatedAt = Clock.UtcNow, UpdatedAt = Clock.UtcNow,
        });

        var ex = await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        ex.InnerException!.Message.ShouldContain("ck_fermenter_capacity");
    }

    [Fact]
    public async Task Updating_changes_the_row_and_records_before_and_after()
    {
        var created = await CreateFermenterAsync("Bucket A", "bucket", 25);

        var update = await SendAsync(HttpMethod.Put, $"/api/fermenters/{created.Id}", new
        {
            name = "Bucket A2", type = "bucket", capacityL = 30, pressureCapable = true, tempControlled = false, notes = "garage", version = created.Version,
        });

        update.Status.ShouldBe(HttpStatusCode.OK);
        Str(update.Data, "name").ShouldBe("Bucket A2");
        update.Version.ShouldNotBe(created.Version);
        await using var db = Factory.NewDb();
        var audit = await db.AuditLog.SingleAsync(x => x.CommandId == update.CommandId);
        audit.Action.ShouldBe("update");
        audit.Before!.ShouldContain("\"Bucket A\"");
        audit.After!.ShouldContain("\"Bucket A2\"");
    }

    [Fact]
    public async Task Saving_without_changing_anything_writes_no_audit_row()
    {
        var created = await CreateFermenterAsync("Bucket A", "bucket", 25);

        var update = await SendAsync(HttpMethod.Put, $"/api/fermenters/{created.Id}", new
        {
            name = "Bucket A", type = "bucket", capacityL = 25, pressureCapable = false, tempControlled = false, version = created.Version,
        });

        update.Status.ShouldBe(HttpStatusCode.OK);
        await using var db = Factory.NewDb();
        (await db.AuditLog.CountAsync(x => x.CommandId == update.CommandId)).ShouldBe(0);
    }

    [Fact]
    public async Task A_stale_version_returns_409_with_the_current_row_and_changes_nothing()
    {
        var created = await CreateFermenterAsync("Bucket A");
        (await SendAsync(HttpMethod.Put, $"/api/fermenters/{created.Id}", new
        {
            name = "Renamed", type = "bucket", capacityL = 25, pressureCapable = false, tempControlled = false, version = created.Version,
        })).Status.ShouldBe(HttpStatusCode.OK);

        var stale = await SendAsync(HttpMethod.Put, $"/api/fermenters/{created.Id}", new
        {
            name = "Other", type = "bucket", capacityL = 25, pressureCapable = false, tempControlled = false, version = created.Version,
        });

        stale.Status.ShouldBe(HttpStatusCode.Conflict);
        stale.Code.ShouldBe("CONCURRENCY_CONFLICT");
        Str(stale.Body.GetProperty("current"), "name").ShouldBe("Renamed");
        Str(await FermenterAsync(created.Id), "name").ShouldBe("Renamed");
    }

    [Fact]
    public async Task An_unknown_fermenter_is_a_404()
    {
        (await Client.GetAsync($"/api/fermenters/{Guid.NewGuid()}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await PostAsync($"/api/fermenters/{Guid.NewGuid()}/retire", new { version = "1" })).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Retiring_hides_the_fermenter_from_the_list_but_keeps_it_readable_and_keeps_its_brews()
    {
        var bucket = await CreateFermenterAsync("Bucket A");
        var brew = await CreateBrewAsync("Saison", bucket.Id, "2026-11-02", 2);

        var retire = await PostAsync($"/api/fermenters/{bucket.Id}/retire", new { version = bucket.Version });

        retire.Status.ShouldBe(HttpStatusCode.OK);
        retire.Data.GetProperty("retiredAt").ValueKind.ShouldBe(JsonValueKind.String);
        (await GetJsonAsync("/api/fermenters")).GetArrayLength().ShouldBe(0);
        (await GetJsonAsync("/api/fermenters?includeRetired=true")).GetArrayLength().ShouldBe(1);
        (await Client.GetAsync($"/api/fermenters/{bucket.Id}")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await BrewAsync(brew.Id)).GetProperty("fermenterId").GetGuid().ShouldBe(bucket.Id);
    }

    [Fact]
    public async Task Retiring_a_fermenter_with_future_brews_warns_and_leaves_them_in_place()
    {
        var bucket = await CreateFermenterAsync("Bucket A");
        var past = await CreateBrewAsync("Old", bucket.Id, "2026-09-07", 2);     // ended before this week
        var running = await CreateBrewAsync("Now", bucket.Id, "2026-11-16", 2);   // running this week
        var future = await CreateBrewAsync("Soon", bucket.Id, "2026-12-14", 2);

        var retire = await PostAsync($"/api/fermenters/{bucket.Id}/retire", new { version = bucket.Version });

        retire.WarningCodes.ShouldBe(["FERMENTER_HAS_FUTURE_BREWS"]);
        var related = retire.Warnings.Single().GetProperty("relatedIds").EnumerateArray().Select(x => x.GetGuid()).ToList();
        related.ShouldBe([running.Id, future.Id], ignoreOrder: true);
        related.ShouldNotContain(past.Id);
        (await BrewAsync(future.Id)).GetProperty("fermenterId").GetGuid().ShouldBe(bucket.Id);
    }

    [Fact]
    public async Task Retiring_twice_is_refused()
    {
        var bucket = await CreateFermenterAsync("Bucket A");
        var first = await PostAsync($"/api/fermenters/{bucket.Id}/retire", new { version = bucket.Version });

        var second = await PostAsync($"/api/fermenters/{bucket.Id}/retire", new { version = first.Version });

        second.Status.ShouldBe(HttpStatusCode.Conflict);
        second.Code.ShouldBe("FERMENTER_RETIRED");
    }

    [Fact]
    public async Task Restoring_brings_the_fermenter_back_to_the_list()
    {
        var bucket = await CreateFermenterAsync("Bucket A");
        var retired = await PostAsync($"/api/fermenters/{bucket.Id}/retire", new { version = bucket.Version });

        var restored = await PostAsync($"/api/fermenters/{bucket.Id}/restore", new { version = retired.Version });

        restored.Status.ShouldBe(HttpStatusCode.OK);
        restored.Data.GetProperty("retiredAt").ValueKind.ShouldBe(JsonValueKind.Null);
        (await GetJsonAsync("/api/fermenters")).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task Reordering_sends_the_complete_list_and_returns_the_new_order()
    {
        var a = await CreateFermenterAsync("A");
        var b = await CreateFermenterAsync("B");
        var c = await CreateFermenterAsync("C");

        var reply = await SendAsync(HttpMethod.Put, "/api/fermenters/order", new { ids = new[] { c.Id, a.Id, b.Id } });

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Data.EnumerateArray().Select(f => Str(f, "name")).ShouldBe(["C", "A", "B"]);
        (await GetJsonAsync("/api/fermenters")).EnumerateArray().Select(f => Str(f, "name")).ShouldBe(["C", "A", "B"]);
    }

    [Fact]
    public async Task Reordering_with_a_missing_or_unknown_id_is_a_400()
    {
        var a = await CreateFermenterAsync("A");
        await CreateFermenterAsync("B");

        (await SendAsync(HttpMethod.Put, "/api/fermenters/order", new { ids = new[] { a.Id } })).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await SendAsync(HttpMethod.Put, "/api/fermenters/order", new { ids = new[] { a.Id, Guid.NewGuid() } })).Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---- Undo and redo --------------------------------------------------------------------------------------

    [Fact]
    public async Task Undoing_a_create_removes_the_fermenter_and_redo_brings_it_back_with_the_same_id()
    {
        var created = await CreateFermenterAsync("Bucket A");

        var undo = await UndoAsync(created.CommandId);
        undo.Status.ShouldBe(HttpStatusCode.OK);
        (await GetJsonAsync("/api/fermenters?includeRetired=true")).GetArrayLength().ShouldBe(0);

        var redo = await UndoAsync(undo.CommandId);
        redo.Status.ShouldBe(HttpStatusCode.OK);
        var list = await GetJsonAsync("/api/fermenters");
        list.GetArrayLength().ShouldBe(1);
        list[0].GetProperty("id").GetGuid().ShouldBe(created.Id);
        Str(list[0], "name").ShouldBe("Bucket A");
    }

    [Fact]
    public async Task Undoing_a_create_is_refused_once_a_brew_has_been_planned_in_the_fermenter()
    {
        var created = await CreateFermenterAsync("Bucket A");
        await CreateBrewAsync("Saison", created.Id, "2026-11-23", 2);

        var undo = await UndoAsync(created.CommandId);

        undo.Status.ShouldBe(HttpStatusCode.Conflict);
        undo.Code.ShouldBe("UNDO_CONFLICT");
        (await GetJsonAsync("/api/fermenters")).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task Undoing_a_retire_and_redoing_it_round_trips()
    {
        var bucket = await CreateFermenterAsync("Bucket A");
        var retire = await PostAsync($"/api/fermenters/{bucket.Id}/retire", new { version = bucket.Version });

        var undo = await UndoAsync(retire.CommandId);
        undo.Status.ShouldBe(HttpStatusCode.OK);
        (await GetJsonAsync("/api/fermenters")).GetArrayLength().ShouldBe(1);

        (await UndoAsync(undo.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        (await GetJsonAsync("/api/fermenters")).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Undoing_a_reorder_restores_the_old_order()
    {
        var a = await CreateFermenterAsync("A");
        var b = await CreateFermenterAsync("B");
        var reorder = await SendAsync(HttpMethod.Put, "/api/fermenters/order", new { ids = new[] { b.Id, a.Id } });

        (await UndoAsync(reorder.CommandId)).Status.ShouldBe(HttpStatusCode.OK);

        (await GetJsonAsync("/api/fermenters")).EnumerateArray().Select(f => Str(f, "name")).ShouldBe(["A", "B"]);
    }

    [Fact]
    public async Task Several_fermenter_commands_can_be_undone_one_after_another()
    {
        var created = await CreateFermenterAsync("Bucket A");
        Clock.Advance(TimeSpan.FromMinutes(1));
        var edit = await SendAsync(HttpMethod.Put, $"/api/fermenters/{created.Id}", new
        {
            name = "Bucket B", type = "bucket", capacityL = 30, pressureCapable = false, tempControlled = false, version = created.Version,
        });
        Clock.Advance(TimeSpan.FromMinutes(1));
        var retire = await PostAsync($"/api/fermenters/{created.Id}/retire", new { version = edit.Version });
        retire.Status.ShouldBe(HttpStatusCode.OK);

        (await UndoAsync(retire.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        (await UndoAsync(edit.CommandId)).Status.ShouldBe(HttpStatusCode.OK);

        var back = await FermenterAsync(created.Id);
        Str(back, "name").ShouldBe("Bucket A");
        back.GetProperty("capacityL").GetDecimal().ShouldBe(25m);
        back.GetProperty("retiredAt").ValueKind.ShouldBe(JsonValueKind.Null);
        (await UndoAsync(created.CommandId)).Status.ShouldBe(HttpStatusCode.OK);   // and finally the create itself
        (await GetJsonAsync("/api/fermenters?includeRetired=true")).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Undoing_an_edit_is_refused_when_the_fermenter_has_changed_since()
    {
        var created = await CreateFermenterAsync("Bucket A");
        var first = await SendAsync(HttpMethod.Put, $"/api/fermenters/{created.Id}", new
        {
            name = "First", type = "bucket", capacityL = 25, pressureCapable = false, tempControlled = false, version = created.Version,
        });
        (await SendAsync(HttpMethod.Put, $"/api/fermenters/{created.Id}", new
        {
            name = "Second", type = "bucket", capacityL = 25, pressureCapable = false, tempControlled = false, version = first.Version,
        })).Status.ShouldBe(HttpStatusCode.OK);

        var undo = await UndoAsync(first.CommandId);

        undo.Status.ShouldBe(HttpStatusCode.Conflict);
        undo.Code.ShouldBe("UNDO_CONFLICT");
        Str(await FermenterAsync(created.Id), "name").ShouldBe("Second");
    }

    [Fact]
    public async Task Repeating_a_command_id_is_refused_so_a_retry_cannot_apply_twice()
    {
        var id = Guid.NewGuid();
        var body = new { name = "Bucket A", type = "bucket", capacityL = 25, pressureCapable = false, tempControlled = false };
        (await SendAsync(HttpMethod.Post, "/api/fermenters", body, id)).Status.ShouldBe(HttpStatusCode.Created);

        var again = await SendAsync(HttpMethod.Post, "/api/fermenters", body, id);

        again.Status.ShouldBe(HttpStatusCode.Conflict);
        again.Code.ShouldBe("COMMAND_ALREADY_APPLIED");
        (await GetJsonAsync("/api/fermenters")).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task History_describes_fermenter_commands_in_words()
    {
        var bucket = await CreateFermenterAsync("Bucket A");
        await PostAsync($"/api/fermenters/{bucket.Id}/retire", new { version = bucket.Version });

        var history = await GetJsonAsync("/api/history?entityType=fermenter");

        history.GetProperty("items").EnumerateArray().Select(i => Str(i, "summary")).ShouldBe(["Retired fermenter Bucket A", "Added fermenter Bucket A"]);
    }
}
