using System.Net;
using System.Text.Json;
using BrewTrack.Api.Brews;
using BrewTrack.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BrewTrack.IntegrationTests;

[Collection(PostgresCollection.Name)]
public class BrewApiTests(PostgresFixture postgres) : BrewApiTestBase(postgres)
{
    private async Task<(Reply Bucket, Reply Conical)> TwoFermentersAsync()
    {
        var bucket = await CreateFermenterAsync("Bucket A");
        var conical = await CreateFermenterAsync("Conical 1", "conical", 60);
        return (bucket, conical);
    }

    // ---- Create ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Creating_an_unscheduled_brew_gets_a_palette_colour_and_one_audit_row()
    {
        var reply = await CreateBrewAsync("Pale Ale");

        Str(reply.Data, "colour").ShouldBe(BrewRules.Palette[0]);
        reply.Data.GetProperty("fermenterId").ValueKind.ShouldBe(JsonValueKind.Null);
        reply.Data.GetProperty("endWeek").ValueKind.ShouldBe(JsonValueKind.Null);
        Str(reply.Data, "source").ShouldBe("planned");
        reply.WarningCodes.ShouldBeEmpty();
        await using var db = Factory.NewDb();
        var audit = await db.AuditLog.SingleAsync(x => x.CommandId == reply.CommandId);
        (audit.EntityType, audit.Action, audit.Command).ShouldBe(("brew", "create", "CreateBrew"));
    }

    [Fact]
    public async Task Successive_brews_take_successive_palette_colours()
    {
        var first = await CreateBrewAsync("One");
        var second = await CreateBrewAsync("Two");

        Str(first.Data, "colour").ShouldBe(BrewRules.Palette[0]);
        Str(second.Data, "colour").ShouldBe(BrewRules.Palette[1]);
    }

    [Fact]
    public async Task A_colour_given_in_the_request_is_kept_in_upper_case()
    {
        var reply = await CreateBrewAsync("Pale Ale", colour: "#3a86ff");

        Str(reply.Data, "colour").ShouldBe("#3A86FF");
    }

    [Fact]
    public async Task Creating_a_scheduled_brew_derives_the_end_week_and_is_not_done()
    {
        var (bucket, _) = await TwoFermentersAsync();

        var reply = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);

        Str(reply.Data, "endWeek").ShouldBe("2026-12-14");   // package by (V20)
        reply.Data.GetProperty("isDone").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task A_brew_that_has_already_ended_is_done()
    {
        var (bucket, _) = await TwoFermentersAsync();

        var reply = await CreateBrewAsync("Old", bucket.Id, "2026-10-19", 3);   // ends Monday 9 Nov, before this week

        reply.Data.GetProperty("isDone").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task A_start_week_that_is_not_a_monday_is_a_400_not_a_monday()
    {
        var (bucket, _) = await TwoFermentersAsync();

        var reply = await PostAsync("/api/brews", new { name = "x", fermenterId = bucket.Id, startWeek = "2026-11-24", durationWeeks = 2 });

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        reply.Code.ShouldBe("NOT_A_MONDAY");
    }

    [Fact]
    public async Task A_half_filled_slot_is_a_400_slot_incomplete()
    {
        var (bucket, _) = await TwoFermentersAsync();

        var reply = await PostAsync("/api/brews", new { name = "x", fermenterId = bucket.Id });

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        reply.Code.ShouldBe("SLOT_INCOMPLETE");
    }

    [Fact]
    public async Task Creating_into_an_unknown_fermenter_is_a_404_and_into_a_retired_one_is_a_409()
    {
        var (bucket, _) = await TwoFermentersAsync();
        (await PostAsync("/api/brews", new { name = "x", fermenterId = Guid.NewGuid(), startWeek = "2026-11-23", durationWeeks = 2 }))
            .Status.ShouldBe(HttpStatusCode.NotFound);
        await PostAsync($"/api/fermenters/{bucket.Id}/retire", new { version = bucket.Version });

        var reply = await PostAsync("/api/brews", new { name = "x", fermenterId = bucket.Id, startWeek = "2026-11-23", durationWeeks = 2 });

        reply.Status.ShouldBe(HttpStatusCode.Conflict);
        reply.Code.ShouldBe("FERMENTER_RETIRED");
    }

    [Fact]
    public async Task Brewfather_fields_are_not_accepted_yet()
    {
        var reply = await PostAsync("/api/brews", new { name = "x", bfBatchId = "abc" });

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);   // unknown property until stage 3
    }

    // ---- Overlap warnings (B5) ------------------------------------------------------------------------------

    [Fact]
    public async Task An_overlap_is_saved_and_reported_as_a_warning_naming_both_brews()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var saison = await CreateBrewAsync("Saison", bucket.Id, "2026-11-23", 3);

        var paleAle = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-12-07", 2);

        paleAle.WarningCodes.ShouldBe(["BREW_OVERLAP"]);
        var warning = paleAle.Warnings.Single();
        Str(warning, "message").ShouldBe("Pale Ale overlaps Saison in Bucket A (W50).");
        warning.GetProperty("entityId").GetGuid().ShouldBe(paleAle.Id);
        warning.GetProperty("relatedIds")[0].GetGuid().ShouldBe(saison.Id);
        (await BrewAsync(paleAle.Id)).GetProperty("startWeek").GetString().ShouldBe("2026-12-07");   // never blocked
    }

    [Fact]
    public async Task Adjacent_brews_and_brews_in_other_fermenters_give_no_warning()
    {
        var (bucket, conical) = await TwoFermentersAsync();
        await CreateBrewAsync("Saison", bucket.Id, "2026-11-23", 3);

        (await CreateBrewAsync("Next", bucket.Id, "2026-12-14", 2)).WarningCodes.ShouldBeEmpty();
        (await CreateBrewAsync("Elsewhere", conical.Id, "2026-11-23", 3)).WarningCodes.ShouldBeEmpty();
    }

    [Fact]
    public async Task Each_overlapped_brew_gets_its_own_warning()
    {
        var (bucket, _) = await TwoFermentersAsync();
        await CreateBrewAsync("A", bucket.Id, "2026-11-23", 1);
        await CreateBrewAsync("B", bucket.Id, "2026-11-30", 1);

        var wide = await CreateBrewAsync("Wide", bucket.Id, "2026-11-23", 3);

        wide.WarningCodes.ShouldBe(["BREW_OVERLAP", "BREW_OVERLAP"]);
    }

    [Fact]
    public async Task Soft_deleted_brews_do_not_cause_overlap_warnings()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var gone = await CreateBrewAsync("Gone", bucket.Id, "2026-11-23", 3);
        await SendAsync(HttpMethod.Delete, $"/api/brews/{gone.Id}?version={gone.Version}");

        (await CreateBrewAsync("Fresh", bucket.Id, "2026-11-23", 3)).WarningCodes.ShouldBeEmpty();
    }

    // ---- Move, resize, unschedule ---------------------------------------------------------------------------

    [Fact]
    public async Task Moving_changes_fermenter_and_week_keeps_the_duration_and_writes_an_audit_row()
    {
        var (bucket, conical) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);

        var move = await MoveAsync(brew, conical.Id, "2026-12-07");

        move.Status.ShouldBe(HttpStatusCode.OK);
        move.Data.GetProperty("fermenterId").GetGuid().ShouldBe(conical.Id);
        Str(move.Data, "startWeek").ShouldBe("2026-12-07");
        move.Data.GetProperty("durationWeeks").GetInt32().ShouldBe(3);
        await using var db = Factory.NewDb();
        var audit = await db.AuditLog.SingleAsync(x => x.CommandId == move.CommandId);
        (audit.Command, audit.Action).ShouldBe(("MoveBrew", "update"));
        audit.Before!.ShouldContain("2026-11-23");
        audit.After!.ShouldContain("2026-12-07");
    }

    [Fact]
    public async Task Moving_onto_another_brew_succeeds_with_an_overlap_warning()
    {
        var (bucket, conical) = await TwoFermentersAsync();
        await CreateBrewAsync("Saison", conical.Id, "2026-11-23", 3);
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);

        var move = await MoveAsync(brew, conical.Id, "2026-12-07");

        move.Status.ShouldBe(HttpStatusCode.OK);
        move.WarningCodes.ShouldBe(["BREW_OVERLAP"]);
    }

    [Fact]
    public async Task Moving_to_a_retired_fermenter_is_a_409()
    {
        var (bucket, conical) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        await PostAsync($"/api/fermenters/{conical.Id}/retire", new { version = conical.Version });

        var move = await MoveAsync(brew, conical.Id, "2026-12-07");

        move.Status.ShouldBe(HttpStatusCode.Conflict);
        move.Code.ShouldBe("FERMENTER_RETIRED");
    }

    [Fact]
    public async Task Moving_to_a_date_that_is_not_a_monday_is_rejected()
    {
        var (bucket, conical) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);

        var move = await MoveAsync(brew, conical.Id, "2026-12-09");

        move.Status.ShouldBe(HttpStatusCode.BadRequest);
        move.Code.ShouldBe("NOT_A_MONDAY");
    }

    [Fact]
    public async Task Moving_an_unscheduled_brew_places_it_with_the_default_duration_from_settings()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale");

        var move = await MoveAsync(brew, bucket.Id, "2026-11-23");

        move.Data.GetProperty("durationWeeks").GetInt32().ShouldBe(3);   // calendar.default_duration_weeks
        await ChangeSettingAsync("calendar.default_duration_weeks", 5);
        var other = await CreateBrewAsync("Other");
        (await MoveAsync(other, bucket.Id, "2027-02-01")).Data.GetProperty("durationWeeks").GetInt32().ShouldBe(5);
    }

    [Fact]
    public async Task Resizing_changes_start_and_duration()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);

        var resize = await PostAsync($"/api/brews/{brew.Id}/resize", new { startWeek = "2026-11-16", durationWeeks = 4, version = brew.Version });

        resize.Status.ShouldBe(HttpStatusCode.OK);
        Str(resize.Data, "startWeek").ShouldBe("2026-11-16");
        resize.Data.GetProperty("durationWeeks").GetInt32().ShouldBe(4);
        Str(resize.Data, "endWeek").ShouldBe("2026-12-14");   // the left handle keeps the end fixed
    }

    [Fact]
    public async Task Resizing_to_zero_weeks_is_a_400_and_changes_nothing()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);

        var resize = await PostAsync($"/api/brews/{brew.Id}/resize", new { startWeek = "2026-11-23", durationWeeks = 0, version = brew.Version });

        resize.Status.ShouldBe(HttpStatusCode.BadRequest);
        (await BrewAsync(brew.Id)).GetProperty("durationWeeks").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task Resizing_an_unscheduled_brew_is_refused()
    {
        var brew = await CreateBrewAsync("Pale Ale");

        var resize = await PostAsync($"/api/brews/{brew.Id}/resize", new { startWeek = "2026-11-23", durationWeeks = 2, version = brew.Version });

        resize.Status.ShouldBe(HttpStatusCode.BadRequest);
        resize.Code.ShouldBe("SLOT_INCOMPLETE");
    }

    [Fact]
    public async Task Unscheduling_clears_the_whole_slot_and_the_brew_appears_in_the_unscheduled_list()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);

        var reply = await PostAsync($"/api/brews/{brew.Id}/unschedule", new { version = brew.Version });

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Data.GetProperty("fermenterId").ValueKind.ShouldBe(JsonValueKind.Null);
        reply.Data.GetProperty("startWeek").ValueKind.ShouldBe(JsonValueKind.Null);
        reply.Data.GetProperty("durationWeeks").ValueKind.ShouldBe(JsonValueKind.Null);
        (await GetJsonAsync("/api/brews?unscheduled=true")).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task The_database_rejects_a_half_filled_slot_and_a_start_that_is_not_a_monday()
    {
        var (bucket, _) = await TwoFermentersAsync();
        await using var db = Factory.NewDb();

        db.Brews.Add(new BrewRow
        {
            Id = Guid.NewGuid(), Name = "Half", Colour = "#E9A23B", FermenterId = bucket.Id, CreatedAt = Clock.UtcNow, UpdatedAt = Clock.UtcNow,
        });
        (await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync())).InnerException!.Message.ShouldContain("ck_brew_slot_all_or_nothing");
        db.ChangeTracker.Clear();

        db.Brews.Add(new BrewRow
        {
            Id = Guid.NewGuid(), Name = "Tuesday", Colour = "#E9A23B", FermenterId = bucket.Id, StartWeek = new DateOnly(2026, 11, 24),
            DurationWeeks = 2, CreatedAt = Clock.UtcNow, UpdatedAt = Clock.UtcNow,
        });
        (await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync())).InnerException!.Message.ShouldContain("ck_brew_start_week_monday");
        db.ChangeTracker.Clear();

        db.Brews.Add(new BrewRow
        {
            Id = Guid.NewGuid(), Name = "Zero", Colour = "#E9A23B", FermenterId = bucket.Id, StartWeek = new DateOnly(2026, 11, 23),
            DurationWeeks = 0, CreatedAt = Clock.UtcNow, UpdatedAt = Clock.UtcNow,
        });
        (await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync())).InnerException!.Message.ShouldContain("ck_brew_duration");
    }

    [Fact]
    public async Task The_database_rejects_a_bad_colour()
    {
        await using var db = Factory.NewDb();
        db.Brews.Add(new BrewRow { Id = Guid.NewGuid(), Name = "x", Colour = "#12345G", CreatedAt = Clock.UtcNow, UpdatedAt = Clock.UtcNow });

        (await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync())).InnerException!.Message.ShouldContain("ck_brew_colour");
    }

    // ---- Update (editor Done) -------------------------------------------------------------------------------

    [Fact]
    public async Task The_editor_saves_all_fields_in_one_command()
    {
        var (bucket, conical) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);

        var update = await SendAsync(HttpMethod.Put, $"/api/brews/{brew.Id}", new
        {
            name = "Pale Ale v2", style = "American Pale", colour = "#112233", volumeL = 23.5, notes = "dry hop",
            fermenterId = conical.Id, startWeek = "2026-11-30", durationWeeks = 4, version = brew.Version,
        });

        update.Status.ShouldBe(HttpStatusCode.OK);
        Str(update.Data, "name").ShouldBe("Pale Ale v2");
        Str(update.Data, "style").ShouldBe("American Pale");
        update.Data.GetProperty("volumeL").GetDecimal().ShouldBe(23.5m);
        update.Data.GetProperty("fermenterId").GetGuid().ShouldBe(conical.Id);
        await using var db = Factory.NewDb();
        (await db.AuditLog.CountAsync(x => x.CommandId == update.CommandId)).ShouldBe(1);
    }

    [Fact]
    public async Task Choosing_unscheduled_in_the_editor_clears_the_whole_slot()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);

        var update = await SendAsync(HttpMethod.Put, $"/api/brews/{brew.Id}", new
        {
            name = "Pale Ale", colour = Str(brew.Data, "colour"), version = brew.Version,
        });

        update.Data.GetProperty("fermenterId").ValueKind.ShouldBe(JsonValueKind.Null);
        update.Data.GetProperty("startWeek").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task A_brew_may_stay_in_a_retired_fermenter_when_edited_but_not_be_put_into_one()
    {
        var (bucket, conical) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        await PostAsync($"/api/fermenters/{bucket.Id}/retire", new { version = bucket.Version });
        await PostAsync($"/api/fermenters/{conical.Id}/retire", new { version = conical.Version });

        var stay = await SendAsync(HttpMethod.Put, $"/api/brews/{brew.Id}", new
        {
            name = "Renamed", colour = Str(brew.Data, "colour"), fermenterId = bucket.Id, startWeek = "2026-11-23", durationWeeks = 3, version = brew.Version,
        });
        stay.Status.ShouldBe(HttpStatusCode.OK);

        var into = await SendAsync(HttpMethod.Put, $"/api/brews/{brew.Id}", new
        {
            name = "Renamed", colour = Str(brew.Data, "colour"), fermenterId = conical.Id, startWeek = "2026-11-23", durationWeeks = 3, version = stay.Version,
        });
        into.Status.ShouldBe(HttpStatusCode.Conflict);
        into.Code.ShouldBe("FERMENTER_RETIRED");
    }

    [Fact]
    public async Task A_stale_version_is_a_409_with_the_current_brew_and_changes_nothing()
    {
        var (bucket, conical) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        (await MoveAsync(brew, conical.Id, "2026-12-07")).Status.ShouldBe(HttpStatusCode.OK);   // someone else moved it

        var stale = await PostAsync($"/api/brews/{brew.Id}/resize", new { startWeek = "2026-11-23", durationWeeks = 6, version = brew.Version });

        stale.Status.ShouldBe(HttpStatusCode.Conflict);
        stale.Code.ShouldBe("CONCURRENCY_CONFLICT");
        Str(stale.Body.GetProperty("current"), "startWeek").ShouldBe("2026-12-07");
        (await BrewAsync(brew.Id)).GetProperty("durationWeeks").GetInt32().ShouldBe(3);
        await using var db = Factory.NewDb();
        (await db.AuditLog.CountAsync(x => x.Command == "ResizeBrew")).ShouldBe(0);
    }

    [Fact]
    public async Task A_database_level_concurrent_change_is_also_caught_by_the_xmin_token()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        await using var first = Factory.NewDb();
        await using var second = Factory.NewDb();
        var a = await first.Brews.SingleAsync();
        var b = await second.Brews.SingleAsync();
        a.Name = "A";
        await first.SaveChangesAsync();
        b.Name = "B";

        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        brew.Id.ShouldBe(a.Id);
    }

    // ---- Duplicate ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Duplicate_copies_the_brew_into_the_next_free_weeks_of_the_same_fermenter()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        await CreateBrewAsync("In the way", bucket.Id, "2026-12-14", 1);

        var copy = await PostAsync($"/api/brews/{brew.Id}/duplicate");

        copy.Status.ShouldBe(HttpStatusCode.Created);
        Str(copy.Data, "name").ShouldBe("Pale Ale (copy)");
        copy.Data.GetProperty("fermenterId").GetGuid().ShouldBe(bucket.Id);
        Str(copy.Data, "startWeek").ShouldBe("2026-12-21");   // 14 Dec is taken, 21 Dec is free for 3 weeks
        copy.Data.GetProperty("durationWeeks").GetInt32().ShouldBe(3);
        copy.WarningCodes.ShouldBeEmpty();
        Str(copy.Data, "colour").ShouldBe(Str(brew.Data, "colour"));
    }

    [Fact]
    public async Task Duplicating_an_unscheduled_brew_gives_an_unscheduled_copy()
    {
        var brew = await CreateBrewAsync("Pale Ale");

        var copy = await PostAsync($"/api/brews/{brew.Id}/duplicate");

        copy.Data.GetProperty("fermenterId").ValueKind.ShouldBe(JsonValueKind.Null);
        copy.Id.ShouldNotBe(brew.Id);
    }

    // ---- Delete and restore ---------------------------------------------------------------------------------

    [Fact]
    public async Task Deleting_is_soft_hides_the_brew_from_lists_and_keeps_the_row()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);

        var delete = await SendAsync(HttpMethod.Delete, $"/api/brews/{brew.Id}?version={brew.Version}");

        delete.Status.ShouldBe(HttpStatusCode.OK);
        delete.Data.GetProperty("deletedAt").ValueKind.ShouldBe(JsonValueKind.String);
        (await GetJsonAsync("/api/brews")).GetArrayLength().ShouldBe(0);
        (await GetJsonAsync("/api/brews?includeDeleted=true")).GetArrayLength().ShouldBe(1);
        (await CalendarAsync("2026-11-16", "2026-12-28")).GetProperty("brews").GetArrayLength().ShouldBe(0);
        await using var db = Factory.NewDb();
        (await db.Brews.CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Editing_or_moving_a_deleted_brew_is_a_404()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        var delete = await SendAsync(HttpMethod.Delete, $"/api/brews/{brew.Id}?version={brew.Version}");

        (await PostAsync($"/api/brews/{brew.Id}/move", new { fermenterId = bucket.Id, startWeek = "2026-11-30", version = delete.Version }))
            .Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Restoring_brings_a_deleted_brew_back_and_warns_if_it_overlaps()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        var delete = await SendAsync(HttpMethod.Delete, $"/api/brews/{brew.Id}?version={brew.Version}");
        await CreateBrewAsync("Took the slot", bucket.Id, "2026-11-23", 3);

        var restore = await PostAsync($"/api/brews/{brew.Id}/restore", new { version = delete.Version });

        restore.Status.ShouldBe(HttpStatusCode.OK);
        restore.WarningCodes.ShouldBe(["BREW_OVERLAP"]);
        (await GetJsonAsync("/api/brews")).GetArrayLength().ShouldBe(2);
    }

    // ---- Undo and redo --------------------------------------------------------------------------------------

    [Fact]
    public async Task Undoing_a_move_puts_the_brew_back_and_redo_moves_it_again()
    {
        var (bucket, conical) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        var move = await MoveAsync(brew, conical.Id, "2026-12-07");

        var undo = await UndoAsync(move.CommandId);
        undo.Status.ShouldBe(HttpStatusCode.OK);
        var afterUndo = await BrewAsync(brew.Id);
        afterUndo.GetProperty("fermenterId").GetGuid().ShouldBe(bucket.Id);
        Str(afterUndo, "startWeek").ShouldBe("2026-11-23");

        var redo = await UndoAsync(undo.CommandId);
        redo.Status.ShouldBe(HttpStatusCode.OK);
        var afterRedo = await BrewAsync(brew.Id);
        afterRedo.GetProperty("fermenterId").GetGuid().ShouldBe(conical.Id);
        Str(afterRedo, "startWeek").ShouldBe("2026-12-07");
    }

    [Fact]
    public async Task Undo_writes_rows_marked_as_an_undo_of_the_original()
    {
        var (bucket, conical) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        var move = await MoveAsync(brew, conical.Id, "2026-12-07");

        var undo = await UndoAsync(move.CommandId);

        await using var db = Factory.NewDb();
        var row = await db.AuditLog.SingleAsync(x => x.CommandId == undo.CommandId);
        row.UndoOf.ShouldBe(move.CommandId);
        row.EntityId.ShouldBe(brew.Id);
    }

    [Fact]
    public async Task Undoing_a_resize_restores_the_old_length()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        var resize = await PostAsync($"/api/brews/{brew.Id}/resize", new { startWeek = "2026-11-23", durationWeeks = 6, version = brew.Version });

        (await UndoAsync(resize.CommandId)).Status.ShouldBe(HttpStatusCode.OK);

        (await BrewAsync(brew.Id)).GetProperty("durationWeeks").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task Undoing_an_unschedule_puts_the_slot_back()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        var unschedule = await PostAsync($"/api/brews/{brew.Id}/unschedule", new { version = brew.Version });

        (await UndoAsync(unschedule.CommandId)).Status.ShouldBe(HttpStatusCode.OK);

        var back = await BrewAsync(brew.Id);
        back.GetProperty("fermenterId").GetGuid().ShouldBe(bucket.Id);
        Str(back, "startWeek").ShouldBe("2026-11-23");
    }

    [Fact]
    public async Task Undoing_a_create_deletes_the_brew_and_redo_restores_it()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var created = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);

        var undo = await UndoAsync(created.CommandId);
        undo.Status.ShouldBe(HttpStatusCode.OK);
        (await GetJsonAsync("/api/brews")).GetArrayLength().ShouldBe(0);

        (await UndoAsync(undo.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        var list = await GetJsonAsync("/api/brews");
        list.GetArrayLength().ShouldBe(1);
        list[0].GetProperty("id").GetGuid().ShouldBe(created.Id);
    }

    [Fact]
    public async Task Undoing_a_delete_restores_the_brew()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        var delete = await SendAsync(HttpMethod.Delete, $"/api/brews/{brew.Id}?version={brew.Version}");

        (await UndoAsync(delete.CommandId)).Status.ShouldBe(HttpStatusCode.OK);

        (await GetJsonAsync("/api/brews")).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task Undoing_an_editor_save_restores_every_field()
    {
        var (bucket, _) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        var update = await SendAsync(HttpMethod.Put, $"/api/brews/{brew.Id}", new
        {
            name = "Changed", colour = "#112233", notes = "n", fermenterId = bucket.Id, startWeek = "2026-12-07", durationWeeks = 2, version = brew.Version,
        });

        (await UndoAsync(update.CommandId)).Status.ShouldBe(HttpStatusCode.OK);

        var back = await BrewAsync(brew.Id);
        Str(back, "name").ShouldBe("Pale Ale");
        Str(back, "colour").ShouldBe(Str(brew.Data, "colour"));
        Str(back, "startWeek").ShouldBe("2026-11-23");
        back.GetProperty("durationWeeks").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task Undo_is_refused_when_the_brew_has_been_changed_since_and_nothing_is_changed()
    {
        var (bucket, conical) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        var move = await MoveAsync(brew, conical.Id, "2026-12-07");
        var resize = await PostAsync($"/api/brews/{brew.Id}/resize", new { startWeek = "2026-12-07", durationWeeks = 5, version = move.Version });
        resize.Status.ShouldBe(HttpStatusCode.OK);

        var undo = await UndoAsync(move.CommandId);

        undo.Status.ShouldBe(HttpStatusCode.Conflict);
        undo.Code.ShouldBe("UNDO_CONFLICT");
        var current = await BrewAsync(brew.Id);
        current.GetProperty("durationWeeks").GetInt32().ShouldBe(5);
        current.GetProperty("fermenterId").GetGuid().ShouldBe(conical.Id);
    }

    [Fact]
    public async Task Several_commands_can_be_undone_one_after_another_and_redone_in_order()
    {
        // The everyday use of undo: make a few changes, press Undo repeatedly, then Redo.
        var (bucket, conical) = await TwoFermentersAsync();
        var created = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        Clock.Advance(TimeSpan.FromMinutes(1));
        var move = await MoveAsync(created, conical.Id, "2026-12-07");
        Clock.Advance(TimeSpan.FromMinutes(1));
        var resize = await PostAsync($"/api/brews/{created.Id}/resize", new { startWeek = "2026-12-07", durationWeeks = 5, version = move.Version });
        Clock.Advance(TimeSpan.FromMinutes(1));
        var edit = await SendAsync(HttpMethod.Put, $"/api/brews/{created.Id}", new
        {
            name = "Renamed", colour = Str(created.Data, "colour"), fermenterId = conical.Id, startWeek = "2026-12-07", durationWeeks = 5, version = resize.Version,
        });
        edit.Status.ShouldBe(HttpStatusCode.OK);

        var undoEdit = await UndoAsync(edit.CommandId);
        var undoResize = await UndoAsync(resize.CommandId);
        var undoMove = await UndoAsync(move.CommandId);
        var undoCreate = await UndoAsync(created.CommandId);

        new[] { undoEdit, undoResize, undoMove, undoCreate }.ShouldAllBe(r => r.Status == HttpStatusCode.OK);
        (await GetJsonAsync("/api/brews")).GetArrayLength().ShouldBe(0);   // the create was undone last

        // Redo in the opposite order (each redo is an undo of the undo) rebuilds everything.
        foreach (var undone in new[] { undoCreate, undoMove, undoResize, undoEdit })
        {
            Clock.Advance(TimeSpan.FromMinutes(1));
            (await UndoAsync(undone.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        }
        var back = await BrewAsync(created.Id);
        Str(back, "name").ShouldBe("Renamed");
        back.GetProperty("fermenterId").GetGuid().ShouldBe(conical.Id);
        Str(back, "startWeek").ShouldBe("2026-12-07");
        back.GetProperty("durationWeeks").GetInt32().ShouldBe(5);
    }

    [Fact]
    public async Task Undoing_the_second_of_two_commands_first_is_still_refused()
    {
        var (bucket, conical) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        Clock.Advance(TimeSpan.FromMinutes(1));
        var move = await MoveAsync(brew, conical.Id, "2026-12-07");
        Clock.Advance(TimeSpan.FromMinutes(1));
        await PostAsync($"/api/brews/{brew.Id}/resize", new { startWeek = "2026-12-07", durationWeeks = 5, version = move.Version });

        var undo = await UndoAsync(move.CommandId);   // the resize came after it and has not been undone

        undo.Status.ShouldBe(HttpStatusCode.Conflict);
        undo.Code.ShouldBe("UNDO_CONFLICT");
    }

    [Fact]
    public async Task Undoing_a_move_that_created_an_overlap_removes_it_and_a_later_undo_of_the_undo_overlaps_again()
    {
        var (bucket, conical) = await TwoFermentersAsync();
        await CreateBrewAsync("Saison", conical.Id, "2026-11-23", 3);
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        var move = await MoveAsync(brew, conical.Id, "2026-12-07");
        move.WarningCodes.ShouldBe(["BREW_OVERLAP"]);

        var undo = await UndoAsync(move.CommandId);
        undo.WarningCodes.ShouldBeEmpty();

        var redo = await UndoAsync(undo.CommandId);
        redo.WarningCodes.ShouldBe(["BREW_OVERLAP"]);
    }

    // ---- History --------------------------------------------------------------------------------------------

    [Fact]
    public async Task History_reads_a_move_in_words_with_fermenter_names_and_weeks()
    {
        var (bucket, conical) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-16", 3);
        await MoveAsync(brew, conical.Id, "2026-11-23");

        var history = await GetJsonAsync("/api/history?entityType=brew");

        Str(history.GetProperty("items")[0], "summary").ShouldBe("Moved Pale Ale from Bucket A W47–W49 to Conical 1 W48–W50");
    }

    [Fact]
    public async Task Renaming_a_fermenter_later_does_not_make_an_undo_look_stale()
    {
        var (bucket, conical) = await TwoFermentersAsync();
        var brew = await CreateBrewAsync("Pale Ale", bucket.Id, "2026-11-23", 3);
        var move = await MoveAsync(brew, conical.Id, "2026-12-07");
        await SendAsync(HttpMethod.Put, $"/api/fermenters/{conical.Id}", new
        {
            name = "Renamed", type = "conical", capacityL = 60, pressureCapable = false, tempControlled = false, version = conical.Version,
        });

        (await UndoAsync(move.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
    }

    // ---- Lists ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_brew_list_can_be_filtered_by_name_range_and_unscheduled()
    {
        var (bucket, _) = await TwoFermentersAsync();
        await CreateBrewAsync("West Coast IPA", bucket.Id, "2026-11-23", 2);
        await CreateBrewAsync("Winter Stout", bucket.Id, "2027-01-04", 2);
        await CreateBrewAsync("Floating Lager");

        (await GetJsonAsync("/api/brews?q=stout")).GetArrayLength().ShouldBe(1);
        (await GetJsonAsync("/api/brews?q=%25")).GetArrayLength().ShouldBe(0);   // a literal percent matches nothing
        (await GetJsonAsync("/api/brews?unscheduled=true")).GetArrayLength().ShouldBe(1);
        (await GetJsonAsync("/api/brews?from=2026-12-07&to=2027-01-04")).EnumerateArray().Select(b => Str(b, "name"))
            .ShouldBe(["Winter Stout"]);   // the IPA ended on 7 Dec (exclusive), so it does not overlap the range
    }

    [Fact]
    public async Task An_unknown_brew_is_a_404()
    {
        (await Client.GetAsync($"/api/brews/{Guid.NewGuid()}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
