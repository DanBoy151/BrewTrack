using System.Net;
using System.Text.Json;
using BrewTrack.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BrewTrack.IntegrationTests;

/// <summary>Kegs, fills and loans through the real API and database (Implementation Plan, stage 2).</summary>
[Collection(PostgresCollection.Name)]
public class KegApiTests(PostgresFixture postgres) : KegApiTestBase(postgres)
{
    // ---- Kegs -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Creating_a_keg_writes_the_row_and_one_audit_row_and_orders_it_last()
    {
        var first = await CreateKegAsync("Keg 01");
        var second = await CreateKegAsync("Keg 02", 30, "sanke");

        second.Data.GetProperty("sortOrder").GetInt32().ShouldBe(1);
        second.Data.GetProperty("volumeL").GetDecimal().ShouldBe(30m);
        (await AuditOfAsync(first.CommandId)).ShouldBe([("keg", "create")]);
        (await GetJsonAsync("/api/kegs")).EnumerateArray().Select(k => Str(k, "name")).ShouldBe(["Keg 01", "Keg 02"]);
    }

    [Theory]
    [InlineData("", 19, "corny")]
    [InlineData("Keg", 0, "corny")]
    [InlineData("Keg", 19, "")]
    public async Task A_keg_with_missing_fields_is_a_400_that_changes_nothing(string name, decimal volumeL, string type)
    {
        var reply = await PostAsync("/api/kegs", new { name, volumeL, type });

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        reply.Code.ShouldBe("VALIDATION_FAILED");
        (await GetJsonAsync("/api/kegs")).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Keg_names_are_unique_among_active_kegs_ignoring_case_and_a_retired_name_can_be_reused()
    {
        var keg = await CreateKegAsync("Keg 07");

        var clash = await PostAsync("/api/kegs", new { name = "keg 07", volumeL = 19, type = "corny" });
        clash.Status.ShouldBe(HttpStatusCode.Conflict);
        clash.Code.ShouldBe("KEG_NAME_TAKEN");

        (await PostAsync($"/api/kegs/{keg.Id}/retire", new { version = keg.Version })).Status.ShouldBe(HttpStatusCode.OK);
        var reused = await CreateKegAsync("Keg 07");

        // The retired one cannot come back while the name is in use.
        var retired = await KegAsync(keg.Id);
        var restore = await PostAsync($"/api/kegs/{keg.Id}/restore", new { version = Str(retired.GetProperty("keg"), "version") });
        restore.Code.ShouldBe("KEG_NAME_TAKEN");
        reused.Status.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Editing_a_keg_with_an_old_version_is_a_conflict_that_carries_the_current_row_and_changes_nothing()
    {
        var keg = await CreateKegAsync("Keg 01");
        (await SendAsync(HttpMethod.Put, $"/api/kegs/{keg.Id}", new { name = "Keg 01", volumeL = 20, type = "corny", version = keg.Version })).Status.ShouldBe(HttpStatusCode.OK);

        var stale = await SendAsync(HttpMethod.Put, $"/api/kegs/{keg.Id}", new { name = "Renamed", volumeL = 20, type = "corny", version = keg.Version });

        stale.Status.ShouldBe(HttpStatusCode.Conflict);
        stale.Code.ShouldBe("CONCURRENCY_CONFLICT");
        stale.Body.GetProperty("current").GetProperty("volumeL").GetDecimal().ShouldBe(20m);
        Str((await KegAsync(keg.Id)).GetProperty("keg"), "name").ShouldBe("Keg 01");
    }

    [Fact]
    public async Task Saving_a_keg_unchanged_writes_no_audit_row()
    {
        var keg = await CreateKegAsync("Keg 01");

        var same = await SendAsync(HttpMethod.Put, $"/api/kegs/{keg.Id}", new { name = "Keg 01", volumeL = 19, type = "corny ball-lock", version = keg.Version });

        same.Status.ShouldBe(HttpStatusCode.OK);
        (await AuditOfAsync(same.CommandId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Retiring_a_keg_warns_about_beer_in_it_a_loan_and_a_tap_but_still_retires()
    {
        var keg = await CreateKegAsync("Keg 01");
        var fill = await CreateFillAsync(keg.Id, "Stout", status: "filled");
        await LoanAsync(keg.Id);
        var (_, tap) = await OneTapAsync();
        (await AssignAsync(tap.Id, fill.Id)).Status.ShouldBe(HttpStatusCode.OK);

        var retire = await PostAsync($"/api/kegs/{keg.Id}/retire", new { version = keg.Version });

        retire.Status.ShouldBe(HttpStatusCode.OK);
        retire.WarningCodes.ShouldBe(["KEG_HAS_OPEN_FILL", "KEG_ON_LOAN", "KEG_ON_TAP"], ignoreOrder: true);
        retire.Data.GetProperty("retiredAt").ValueKind.ShouldNotBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task A_retired_keg_cannot_take_new_fills_or_loans_and_is_listed_only_when_asked_for()
    {
        var keg = await CreateKegAsync("Keg 01");
        await PostAsync($"/api/kegs/{keg.Id}/retire", new { version = keg.Version });

        (await CreateFillRawAsync(keg.Id)).Code.ShouldBe("KEG_RETIRED");
        (await PostAsync($"/api/kegs/{keg.Id}/loans", new { borrower = "Sam", dateOut = "2026-11-10", expectedReturn = "2026-11-20" })).Code.ShouldBe("KEG_RETIRED");
        (await GetJsonAsync("/api/kegs")).GetArrayLength().ShouldBe(0);
        (await GetJsonAsync("/api/kegs?includeRetired=true")).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task Kegs_can_be_reordered_and_the_list_must_be_complete()
    {
        var a = await CreateKegAsync("Keg A");
        var b = await CreateKegAsync("Keg B");
        var c = await CreateKegAsync("Keg C");

        (await SendAsync(HttpMethod.Put, "/api/kegs/order", new { ids = new[] { c.Id, a.Id, b.Id } })).Status.ShouldBe(HttpStatusCode.OK);
        (await GetJsonAsync("/api/kegs")).EnumerateArray().Select(k => Str(k, "name")).ShouldBe(["Keg C", "Keg A", "Keg B"]);

        var incomplete = await SendAsync(HttpMethod.Put, "/api/kegs/order", new { ids = new[] { a.Id } });
        incomplete.Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_keg_is_returned_with_its_current_fill_open_loan_and_tap()
    {
        var keg = await CreateKegAsync("Keg 01");
        var fill = await CreateFillAsync(keg.Id, "Stout", status: "filled", expectedEmptyWeek: "2026-12-14");
        await LoanAsync(keg.Id, "Sam");
        var (_, tap) = await OneTapAsync("Tap 2");
        await AssignAsync(tap.Id, fill.Id);

        var detail = await KegAsync(keg.Id);

        Str(detail.GetProperty("currentFill"), "beer").ShouldBe("Stout");
        Str(detail.GetProperty("openLoan"), "borrower").ShouldBe("Sam");
        Str(detail.GetProperty("onTap"), "tapName").ShouldBe("Tap 2");
    }

    [Fact]
    public async Task An_unknown_keg_is_a_404()
    {
        (await Client.GetAsync($"/api/kegs/{Guid.NewGuid()}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---- Fills ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Creating_a_fill_writes_the_row_and_an_audit_row_and_names_the_beer()
    {
        var keg = await CreateKegAsync("Keg 01");
        var brew = await CreateBrewAsync("Winter Stout", colour: "#5B3A2E");

        var fill = await CreateFillAsync(keg.Id, label: null, brewId: brew.Id, volumeL: 18, expectedEmptyWeek: "2026-12-14");

        Str(fill.Data, "beer").ShouldBe("Winter Stout");
        Str(fill.Data, "colour").ShouldBe("#5B3A2E");
        Str(fill.Data, "status").ShouldBe("planned");
        Str(fill.Data, "lastWeek").ShouldBe("2026-12-14");
        (await AuditOfAsync(fill.CommandId)).ShouldBe([("keg_fill", "create")]);
        fill.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_fill_larger_than_the_keg_is_saved_with_a_warning()
    {
        var keg = await CreateKegAsync("Keg 01", 19);

        var fill = await CreateFillRawAsync(keg.Id, volumeL: 25);

        fill.Status.ShouldBe(HttpStatusCode.Created);
        fill.WarningCodes.ShouldBe(["FILL_EXCEEDS_KEG_VOLUME"]);
        (await FillAsync(fill.Id)).GetProperty("volumeL").GetDecimal().ShouldBe(25m);
    }

    [Fact]
    public async Task Overlapping_fills_in_one_keg_are_saved_with_a_warning_naming_the_other_beer()
    {
        var keg = await CreateKegAsync("Keg 01");
        await CreateFillAsync(keg.Id, "Stout", filledWeek: "2026-11-16", expectedEmptyWeek: "2026-12-07");

        var second = await CreateFillRawAsync(keg.Id, "Pale", filledWeek: "2026-11-30");

        second.Status.ShouldBe(HttpStatusCode.Created);
        second.WarningCodes.ShouldBe(["KEG_FILL_OVERLAP"]);
        second.Warnings.First().GetProperty("message").GetString()!.ShouldContain("Stout");
    }

    [Fact]
    public async Task Back_to_back_fills_do_not_warn()
    {
        var keg = await CreateKegAsync("Keg 01");
        await CreateFillAsync(keg.Id, "Stout", filledWeek: "2026-11-16", expectedEmptyWeek: "2026-11-23");

        (await CreateFillAsync(keg.Id, "Pale", filledWeek: "2026-11-30")).Warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task Filling_a_keg_that_is_out_on_loan_warns()
    {
        var keg = await CreateKegAsync("Keg 01");
        await LoanAsync(keg.Id);

        (await CreateFillRawAsync(keg.Id)).WarningCodes.ShouldBe(["KEG_ON_LOAN"]);
    }

    [Fact]
    public async Task A_fill_week_that_is_not_a_monday_is_a_400_not_a_monday()
    {
        var keg = await CreateKegAsync("Keg 01");

        var reply = await CreateFillRawAsync(keg.Id, filledWeek: "2026-11-18");

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        reply.Code.ShouldBe("NOT_A_MONDAY");
    }

    [Fact]
    public async Task A_fill_needs_a_brew_or_a_label_and_a_brew_must_exist_and_not_be_deleted()
    {
        var keg = await CreateKegAsync("Keg 01");
        (await CreateFillRawAsync(keg.Id, label: null)).Code.ShouldBe("VALIDATION_FAILED");
        (await CreateFillRawAsync(keg.Id, label: null, brewId: Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);

        var brew = await CreateBrewAsync("Gone");
        await SendAsync(HttpMethod.Delete, $"/api/brews/{brew.Id}?version={brew.Version}");
        (await CreateFillRawAsync(keg.Id, label: null, brewId: brew.Id)).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_batch_can_be_split_across_kegs_in_one_command_and_undo_removes_all_of_it()
    {
        var a = await CreateKegAsync("Keg A", 19);
        var b = await CreateKegAsync("Keg B", 10);
        var brew = await CreateBrewAsync("Winter Stout");

        var split = await PostAsync($"/api/brews/{brew.Id}/keg-fills", new
        {
            fills = new object[]
            {
                new { kegId = a.Id, volumeL = 19, filledWeek = "2026-11-16" },
                new { kegId = b.Id, volumeL = 12, filledWeek = "2026-11-16" },   // more than Keg B holds
            },
        });

        split.Status.ShouldBe(HttpStatusCode.Created, split.Body.GetRawText());
        split.Data.GetArrayLength().ShouldBe(2);
        split.WarningCodes.ShouldBe(["FILL_EXCEEDS_KEG_VOLUME"]);
        (await AuditOfAsync(split.CommandId)).ShouldBe([("keg_fill", "create"), ("keg_fill", "create")]);
        (await GetJsonAsync($"/api/keg-fills?brewId={brew.Id}")).GetArrayLength().ShouldBe(2);

        (await UndoAsync(split.CommandId)).Status.ShouldBe(HttpStatusCode.OK);

        (await GetJsonAsync($"/api/keg-fills?brewId={brew.Id}")).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Status_can_move_in_any_direction_and_emptied_always_has_a_week()
    {
        var keg = await CreateKegAsync("Keg 01");
        var fill = await CreateFillAsync(keg.Id, "Stout");
        object Update(string status, string version, string? emptied = null) => new
        {
            kegId = keg.Id, label = "Stout", volumeL = 19, filledWeek = "2026-11-16", status, emptiedWeek = emptied, version,
        };

        var filled = await SendAsync(HttpMethod.Put, $"/api/keg-fills/{fill.Id}", Update("filled", fill.Version));
        Str(filled.Data, "status").ShouldBe("filled");

        var emptied = await SendAsync(HttpMethod.Put, $"/api/keg-fills/{fill.Id}", Update("emptied", filled.Version));
        Str(emptied.Data, "emptiedWeek").ShouldBe("2026-11-16");   // this week, the default

        var planned = await SendAsync(HttpMethod.Put, $"/api/keg-fills/{fill.Id}", Update("planned", emptied.Version));
        Str(planned.Data, "status").ShouldBe("planned");
        planned.Data.GetProperty("emptiedWeek").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Emptying_a_fill_uses_this_week_or_the_week_given_and_is_refused_before_the_fill_week()
    {
        var keg = await CreateKegAsync("Keg 01");
        var fill = await CreateFillAsync(keg.Id, "Stout", filledWeek: "2026-10-26", status: "filled");

        var bad = await PostAsync($"/api/keg-fills/{fill.Id}/empty", new { emptiedWeek = "2026-10-19", version = fill.Version });
        bad.Status.ShouldBe(HttpStatusCode.BadRequest);

        var done = await PostAsync($"/api/keg-fills/{fill.Id}/empty", new { version = fill.Version });
        Str(done.Data, "status").ShouldBe("emptied");
        Str(done.Data, "emptiedWeek").ShouldBe("2026-11-16");

        var undo = await UndoAsync(done.CommandId);
        undo.Status.ShouldBe(HttpStatusCode.OK);
        Str(await FillAsync(fill.Id), "status").ShouldBe("filled");
    }

    [Fact]
    public async Task A_fill_with_no_tap_history_can_be_deleted_and_undo_brings_it_back()
    {
        var keg = await CreateKegAsync("Keg 01");
        var fill = await CreateFillAsync(keg.Id, "Mistake");

        var deleted = await SendAsync(HttpMethod.Delete, $"/api/keg-fills/{fill.Id}?version={fill.Version}");

        deleted.Status.ShouldBe(HttpStatusCode.OK);
        (await Client.GetAsync($"/api/keg-fills/{fill.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await AuditOfAsync(deleted.CommandId)).ShouldBe([("keg_fill", "delete")]);

        (await UndoAsync(deleted.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        Str(await FillAsync(fill.Id), "label").ShouldBe("Mistake");
    }

    [Fact]
    public async Task A_fill_that_has_been_on_a_tap_cannot_be_deleted()
    {
        var keg = await CreateKegAsync("Keg 01");
        var fill = await CreateFillAsync(keg.Id, "Stout", status: "filled");
        var (_, tap) = await OneTapAsync();
        await AssignAsync(tap.Id, fill.Id);
        await PostAsync($"/api/taps/{tap.Id}/clear", new { });   // off the tap again, but it has history

        var reply = await SendAsync(HttpMethod.Delete, $"/api/keg-fills/{fill.Id}?version={fill.Version}");

        reply.Status.ShouldBe(HttpStatusCode.Conflict);
        reply.Code.ShouldBe("FILL_HAS_TAP_HISTORY");
        (await Client.GetAsync($"/api/keg-fills/{fill.Id}")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Deleting_a_fill_frees_a_queue_item_that_named_it_and_undo_puts_the_link_back()
    {
        var keg = await CreateKegAsync("Keg 01");
        var brew = await CreateBrewAsync("Stout");
        var fill = await CreateFillAsync(keg.Id, label: null, brewId: brew.Id);
        var (_, tap) = await OneTapAsync();
        var item = await QueueAddAsync(tap.Id, brew.Id, kegFillId: fill.Id);
        item.Status.ShouldBe(HttpStatusCode.Created, item.Body.GetRawText());

        var deleted = await SendAsync(HttpMethod.Delete, $"/api/keg-fills/{fill.Id}?version={fill.Version}");

        deleted.Status.ShouldBe(HttpStatusCode.OK);
        (await AuditOfAsync(deleted.CommandId)).ShouldBe([("tap_queue_item", "update"), ("keg_fill", "delete")]);
        (await QueueAsync(tap.Id))[0].GetProperty("kegFillId").ValueKind.ShouldBe(JsonValueKind.Null);

        (await UndoAsync(deleted.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        (await QueueAsync(tap.Id))[0].GetProperty("kegFillId").GetGuid().ShouldBe(fill.Id);
    }

    [Fact]
    public async Task Fills_are_listed_newest_first_and_filtered_by_keg_status_and_range()
    {
        var a = await CreateKegAsync("Keg A");
        var b = await CreateKegAsync("Keg B");
        await CreateFillAsync(a.Id, "Old", filledWeek: "2026-09-07", expectedEmptyWeek: "2026-10-05");
        await CreateFillAsync(a.Id, "New", filledWeek: "2026-11-16", status: "filled");
        await CreateFillAsync(b.Id, "Other", filledWeek: "2026-11-23");

        (await GetJsonAsync($"/api/kegs/{a.Id}/fills")).EnumerateArray().Select(f => Str(f, "label")).ShouldBe(["New", "Old"]);
        (await GetJsonAsync("/api/keg-fills?status=filled")).EnumerateArray().Select(f => Str(f, "label")).ShouldBe(["New"]);
        (await GetJsonAsync("/api/keg-fills?from=2026-11-16&to=2026-11-23")).EnumerateArray().Select(f => Str(f, "label")).Order().ShouldBe(["New", "Other"]);
        (await Client.GetAsync("/api/keg-fills?status=lost")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Deleting_a_brew_that_has_been_kegged_needs_force_then_the_fills_keep_its_name()
    {
        var keg = await CreateKegAsync("Keg 01");
        var brew = await CreateBrewAsync("Winter Stout");
        var fill = await CreateFillAsync(keg.Id, label: null, brewId: brew.Id);

        var refused = await SendAsync(HttpMethod.Delete, $"/api/brews/{brew.Id}?version={brew.Version}");
        refused.Status.ShouldBe(HttpStatusCode.Conflict);
        refused.Code.ShouldBe("BREW_HAS_KEG_FILLS");
        (await BrewAsync(brew.Id)).GetProperty("deletedAt").ValueKind.ShouldBe(JsonValueKind.Null);

        var forced = await SendAsync(HttpMethod.Delete, $"/api/brews/{brew.Id}?version={brew.Version}&force=true");
        forced.Status.ShouldBe(HttpStatusCode.OK);
        var after = await FillAsync(fill.Id);
        Str(after, "label").ShouldBe("Winter Stout");
        Str(after, "beer").ShouldBe("Winter Stout");   // the brew is gone, the name stays

        (await UndoAsync(forced.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        (await FillAsync(fill.Id)).GetProperty("label").ValueKind.ShouldBe(JsonValueKind.Null);
        (await BrewAsync(brew.Id)).GetProperty("deletedAt").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Deleting_a_queued_brew_removes_its_queue_items_and_undo_puts_them_back_in_place()
    {
        var brew = await CreateBrewAsync("IPA");
        var other = await CreateBrewAsync("Lager");
        var (_, tap) = await OneTapAsync();
        await QueueAddAsync(tap.Id, brew.Id);
        await QueueAddAsync(tap.Id, other.Id);

        var deleted = await SendAsync(HttpMethod.Delete, $"/api/brews/{brew.Id}?version={brew.Version}");

        deleted.Status.ShouldBe(HttpStatusCode.OK);
        (await QueueAsync(tap.Id)).EnumerateArray().Select(i => Str(i, "beerName")).ShouldBe(["Lager"]);

        (await UndoAsync(deleted.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        (await QueueAsync(tap.Id)).EnumerateArray().Select(i => Str(i, "beerName")).ShouldBe(["IPA", "Lager"]);
    }

    // ---- Loans ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_keg_can_be_loaned_out_but_not_twice_until_it_is_returned()
    {
        var keg = await CreateKegAsync("Keg 01");
        var loan = await LoanAsync(keg.Id, "Sam");
        (await AuditOfAsync(loan.CommandId)).ShouldBe([("keg_loan", "create")]);

        var second = await PostAsync($"/api/kegs/{keg.Id}/loans", new { borrower = "Alex", dateOut = "2026-11-12", expectedReturn = "2026-11-30" });
        second.Status.ShouldBe(HttpStatusCode.Conflict);
        second.Code.ShouldBe("KEG_ALREADY_LOANED");

        (await PostAsync($"/api/keg-loans/{loan.Id}/return", new { version = loan.Version })).Status.ShouldBe(HttpStatusCode.OK);
        (await LoanAsync(keg.Id, "Alex")).Status.ShouldBe(HttpStatusCode.Created);
        (await GetJsonAsync("/api/keg-loans")).GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task A_loan_cannot_be_expected_back_before_it_went_out()
    {
        var keg = await CreateKegAsync("Keg 01");

        var reply = await PostAsync($"/api/kegs/{keg.Id}/loans", new { borrower = "Sam", dateOut = "2026-11-12", expectedReturn = "2026-11-11" });

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        reply.Code.ShouldBe("VALIDATION_FAILED");
    }

    [Fact]
    public async Task Overdue_follows_the_clock_and_the_overdue_filter_lists_only_late_open_loans()
    {
        var a = await CreateKegAsync("Keg A");
        var b = await CreateKegAsync("Keg B");
        var c = await CreateKegAsync("Keg C");
        await LoanAsync(a.Id, "Late", "2026-11-01", "2026-11-10");        // today is 2026-11-18: eight days late
        await LoanAsync(b.Id, "Due today", "2026-11-01", "2026-11-18");   // due today is not late yet
        var returned = await LoanAsync(c.Id, "Back", "2026-11-01", "2026-11-05");
        await PostAsync($"/api/keg-loans/{returned.Id}/return", new { returnedOn = "2026-11-12", version = returned.Version });

        var all = (await GetJsonAsync("/api/keg-loans")).EnumerateArray().ToDictionary(l => Str(l, "borrower"));
        all["Late"].GetProperty("overdue").GetBoolean().ShouldBeTrue();
        all["Late"].GetProperty("daysOverdue").GetInt32().ShouldBe(8);
        all["Due today"].GetProperty("overdue").GetBoolean().ShouldBeFalse();
        all["Back"].GetProperty("overdue").GetBoolean().ShouldBeFalse();

        (await GetJsonAsync("/api/keg-loans?overdue=true")).EnumerateArray().Select(l => Str(l, "borrower")).ShouldBe(["Late"]);
        (await GetJsonAsync("/api/keg-loans?open=true")).GetArrayLength().ShouldBe(2);

        Clock.Advance(TimeSpan.FromDays(3));   // 2026-11-21: now the second one is late too
        (await GetJsonAsync("/api/keg-loans?overdue=true")).GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task Returning_a_loan_defaults_to_today_and_cannot_be_done_twice_or_before_the_keg_went_out()
    {
        var keg = await CreateKegAsync("Keg 01");
        var loan = await LoanAsync(keg.Id, dateOut: "2026-11-10");

        var early = await PostAsync($"/api/keg-loans/{loan.Id}/return", new { returnedOn = "2026-11-09", version = loan.Version });
        early.Status.ShouldBe(HttpStatusCode.BadRequest);

        var returned = await PostAsync($"/api/keg-loans/{loan.Id}/return", new { version = loan.Version });
        Str(returned.Data, "returnedOn").ShouldBe("2026-11-18");

        var again = await PostAsync($"/api/keg-loans/{loan.Id}/return", new { version = returned.Version });
        again.Status.ShouldBe(HttpStatusCode.Conflict);
        again.Code.ShouldBe("LOAN_ALREADY_RETURNED");
    }

    [Fact]
    public async Task Undoing_a_return_reopens_the_loan_unless_the_keg_has_been_loaned_again()
    {
        var keg = await CreateKegAsync("Keg 01");
        var loan = await LoanAsync(keg.Id, "Sam");
        var returned = await PostAsync($"/api/keg-loans/{loan.Id}/return", new { version = loan.Version });

        (await UndoAsync(returned.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        (await GetJsonAsync("/api/keg-loans?open=true")).GetArrayLength().ShouldBe(1);

        // Return again (a fresh command), loan it to someone else, and the old return can no longer be undone.
        var second = await PostAsync($"/api/keg-loans/{loan.Id}/return", new { version = (await GetJsonAsync("/api/keg-loans"))[0].GetProperty("version").GetString() });
        await LoanAsync(keg.Id, "Alex");
        var undo = await UndoAsync(second.CommandId);
        undo.Status.ShouldBe(HttpStatusCode.Conflict);
        undo.Code.ShouldBe("UNDO_CONFLICT");
    }

    [Fact]
    public async Task Editing_a_loan_changes_the_row_and_undo_restores_it()
    {
        var keg = await CreateKegAsync("Keg 01");
        var loan = await LoanAsync(keg.Id, "Sam", "2026-11-10", "2026-11-20");

        var edited = await SendAsync(HttpMethod.Put, $"/api/keg-loans/{loan.Id}",
            new { borrower = "Sam B", dateOut = "2026-11-10", expectedReturn = "2026-12-20", version = loan.Version });
        Str(edited.Data, "expectedReturn").ShouldBe("2026-12-20");

        (await UndoAsync(edited.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        var back = (await GetJsonAsync("/api/keg-loans"))[0];
        Str(back, "borrower").ShouldBe("Sam");
        Str(back, "expectedReturn").ShouldBe("2026-11-20");
    }

    // ---- Undo of kegs -----------------------------------------------------------------------------------------

    [Fact]
    public async Task Undo_and_redo_of_creating_updating_and_retiring_a_keg()
    {
        var created = await CreateKegAsync("Keg 01");
        var updated = await SendAsync(HttpMethod.Put, $"/api/kegs/{created.Id}", new { name = "Keg 01", volumeL = 25, type = "sanke", version = created.Version });
        var retired = await PostAsync($"/api/kegs/{created.Id}/retire", new { version = updated.Version });

        (await UndoAsync(retired.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        (await KegAsync(created.Id)).GetProperty("keg").GetProperty("retiredAt").ValueKind.ShouldBe(JsonValueKind.Null);

        var undoUpdate = await UndoAsync(updated.CommandId);
        undoUpdate.Status.ShouldBe(HttpStatusCode.OK);
        (await KegAsync(created.Id)).GetProperty("keg").GetProperty("volumeL").GetDecimal().ShouldBe(19m);

        var redo = await UndoAsync(undoUpdate.CommandId);   // redo is an undo of the undo
        redo.Status.ShouldBe(HttpStatusCode.OK);
        (await KegAsync(created.Id)).GetProperty("keg").GetProperty("volumeL").GetDecimal().ShouldBe(25m);
    }

    [Fact]
    public async Task Undoing_the_creation_of_a_keg_that_has_fills_is_refused_and_otherwise_removes_it()
    {
        var keg = await CreateKegAsync("Keg 01");
        var empty = await CreateKegAsync("Keg 02");
        await CreateFillAsync(keg.Id);

        var refused = await UndoAsync(keg.CommandId);
        refused.Status.ShouldBe(HttpStatusCode.Conflict);
        refused.Code.ShouldBe("UNDO_CONFLICT");

        (await UndoAsync(empty.CommandId)).Status.ShouldBe(HttpStatusCode.OK);
        await using var db = Factory.NewDb();
        (await db.Kegs.CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Undoing_a_fill_after_it_was_edited_is_refused_and_changes_nothing()
    {
        var keg = await CreateKegAsync("Keg 01");
        var fill = await CreateFillAsync(keg.Id, "Stout");
        await SendAsync(HttpMethod.Put, $"/api/keg-fills/{fill.Id}", new
        {
            kegId = keg.Id, label = "Stout v2", volumeL = 19, filledWeek = "2026-11-16", status = "planned", version = fill.Version,
        });

        var undo = await UndoAsync(fill.CommandId);

        undo.Status.ShouldBe(HttpStatusCode.Conflict);
        Str(await FillAsync(fill.Id), "label").ShouldBe("Stout v2");
    }

    [Fact]
    public async Task A_repeated_command_id_is_applied_once()
    {
        var id = Guid.NewGuid();
        var first = await SendAsync(HttpMethod.Post, "/api/kegs", new { name = "Keg 01", volumeL = 19, type = "corny" }, id);
        var second = await SendAsync(HttpMethod.Post, "/api/kegs", new { name = "Keg 02", volumeL = 19, type = "corny" }, id);

        first.Status.ShouldBe(HttpStatusCode.Created);
        second.Status.ShouldBe(HttpStatusCode.Conflict);
        second.Code.ShouldBe("COMMAND_ALREADY_APPLIED");
        (await GetJsonAsync("/api/kegs")).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task The_history_describes_keg_actions_in_plain_words()
    {
        var keg = await CreateKegAsync("Keg 07");
        await CreateFillAsync(keg.Id, "Winter Stout", status: "filled");
        await LoanAsync(keg.Id, "Sam");

        var history = await GetJsonAsync("/api/history");

        history.GetProperty("items").EnumerateArray().Select(i => Str(i, "summary")).ShouldBe(
            ["Loaned Keg 07 to Sam", "Filled Keg 07 with Winter Stout", "Added keg Keg 07"]);
    }
}
