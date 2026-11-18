using System.Net;
using BrewTrack.IntegrationTests.Infrastructure;
using Shouldly;

namespace BrewTrack.IntegrationTests;

[Collection(PostgresCollection.Name)]
public class UndoAndHistoryApiTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    private Task<HttpResponseMessage> UndoAsync(Guid commandId) =>
        Client.PostAsync($"/api/commands/{commandId}/undo", content: null);

    private async Task<string> ThemeAsync() =>
        (await GetJsonAsync("/api/settings")).GetProperty("ui.theme").GetString()!;

    [Fact]
    public async Task Undo_puts_the_setting_back_and_returns_its_own_command()
    {
        var change = await ChangeSettingAsync("ui.theme", "dark");

        var response = await UndoAsync(change);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadAsync(response);
        body.GetProperty("commandId").GetGuid().ShouldNotBe(change);
        body.GetProperty("data").GetProperty("undoneCommandId").GetGuid().ShouldBe(change);
        body.GetProperty("data").GetProperty("rowsReverted").GetInt32().ShouldBe(1);
        (await ThemeAsync()).ShouldBe("system");
    }

    [Fact]
    public async Task Redo_is_an_undo_of_the_undo()
    {
        var change = await ChangeSettingAsync("ui.theme", "dark");
        var undo = (await ReadAsync(await UndoAsync(change))).GetProperty("commandId").GetGuid();

        (await UndoAsync(undo)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await ThemeAsync()).ShouldBe("dark");
    }

    [Fact]
    public async Task History_marks_the_original_as_undone_and_clears_the_mark_after_a_redo()
    {
        var change = await ChangeSettingAsync("ui.theme", "dark");
        var undo = (await ReadAsync(await UndoAsync(change))).GetProperty("commandId").GetGuid();

        var afterUndo = await GetJsonAsync($"/api/history/{change}");
        afterUndo.GetProperty("undone").GetBoolean().ShouldBeTrue();

        await UndoAsync(undo);   // redo
        var afterRedo = await GetJsonAsync($"/api/history/{change}");
        afterRedo.GetProperty("undone").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task The_undo_rows_in_the_audit_log_point_at_the_original_command()
    {
        var change = await ChangeSettingAsync("ui.theme", "dark");
        var undo = (await ReadAsync(await UndoAsync(change))).GetProperty("commandId").GetGuid();

        var detail = await GetJsonAsync($"/api/history/{undo}");

        detail.GetProperty("undoOf").GetGuid().ShouldBe(change);
        detail.GetProperty("command").GetString().ShouldBe("Undo");
        detail.GetProperty("rows")[0].GetProperty("summary").GetString().ShouldBe("Undid: Changed ui.theme from dark to system");
    }

    [Fact]
    public async Task Undo_is_refused_with_a_409_when_the_setting_was_changed_again_since()
    {
        var first = await ChangeSettingAsync("ui.theme", "dark");
        await ChangeSettingAsync("ui.theme", "light");

        var response = await UndoAsync(first);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await ReadAsync(response);
        problem.GetProperty("code").GetString().ShouldBe("UNDO_CONFLICT");
        problem.GetProperty("errors").EnumerateObject().Single().Name.ShouldStartWith("setting:");
        (await ThemeAsync()).ShouldBe("light");   // nothing was changed
    }

    [Fact]
    public async Task Undoing_the_same_command_twice_is_refused_the_second_time()
    {
        var change = await ChangeSettingAsync("ui.theme", "dark");
        await UndoAsync(change);

        var second = await UndoAsync(change);

        second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ReadAsync(second)).GetProperty("code").GetString().ShouldBe("UNDO_CONFLICT");
    }

    [Fact]
    public async Task Undoing_an_unknown_command_is_a_404()
    {
        var response = await UndoAsync(Guid.NewGuid());

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ReadAsync(response)).GetProperty("code").GetString().ShouldBe("NOT_FOUND");
    }

    [Fact]
    public async Task History_lists_newest_first_with_readable_summaries()
    {
        await ChangeSettingAsync("units.system", "imperial");
        await ChangeSettingAsync("ui.theme", "dark");
        await ChangeSettingAsync("sync.interval_minutes", 60);

        var page = await GetJsonAsync("/api/history");

        var items = page.GetProperty("items").EnumerateArray().ToList();
        items.Select(i => i.GetProperty("summary").GetString()).ShouldBe(
        [
            "Changed sync.interval_minutes from 180 to 60",
            "Changed ui.theme from system to dark",
            "Changed units.system from metric to imperial",
        ]);
        items.ShouldAllBe(i => i.GetProperty("entityType").GetString() == "setting" && !i.GetProperty("undone").GetBoolean());
        page.GetProperty("nextBefore").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
    }

    [Fact]
    public async Task History_pages_with_a_cursor()
    {
        for (var i = 1; i <= 5; i++) await ChangeSettingAsync("sync.interval_minutes", 60 + i);

        var first = await GetJsonAsync("/api/history?limit=2");
        first.GetProperty("items").GetArrayLength().ShouldBe(2);
        var cursor = first.GetProperty("nextBefore").GetInt64();

        var second = await GetJsonAsync($"/api/history?limit=2&before={cursor}");
        second.GetProperty("items").GetArrayLength().ShouldBe(2);
        second.GetProperty("items")[0].GetProperty("id").GetInt64().ShouldBeLessThan(cursor);

        var third = await GetJsonAsync($"/api/history?limit=2&before={second.GetProperty("nextBefore").GetInt64()}");
        third.GetProperty("items").GetArrayLength().ShouldBe(1);
        third.GetProperty("nextBefore").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
    }

    [Fact]
    public async Task History_filters_by_command_and_entity_type()
    {
        var change = await ChangeSettingAsync("ui.theme", "dark");
        await ChangeSettingAsync("units.system", "imperial");

        var byCommand = await GetJsonAsync($"/api/history?commandId={change}");
        byCommand.GetProperty("items").GetArrayLength().ShouldBe(1);

        (await GetJsonAsync("/api/history?entityType=setting")).GetProperty("items").GetArrayLength().ShouldBe(2);
        (await GetJsonAsync("/api/history?entityType=brew")).GetProperty("items").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task A_command_detail_has_every_row_with_its_before_and_after_snapshots()
    {
        var commandId = Guid.NewGuid();
        await PatchSettingsAsync(new Dictionary<string, object> { ["units.system"] = "imperial", ["ui.theme"] = "dark" }, commandId);

        var detail = await GetJsonAsync($"/api/history/{commandId}");

        detail.GetProperty("command").GetString().ShouldBe("PatchSettings");
        var rows = detail.GetProperty("rows").EnumerateArray().ToList();
        rows.Count.ShouldBe(2);
        var theme = rows.Single(r => r.GetProperty("after").GetProperty("key").GetString() == "ui.theme");
        theme.GetProperty("before").GetProperty("value").GetString().ShouldBe("system");
        theme.GetProperty("after").GetProperty("value").GetString().ShouldBe("dark");
    }

    [Fact]
    public async Task An_unknown_command_in_history_is_a_404()
    {
        (await Client.GetAsync($"/api/history/{Guid.NewGuid()}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task An_oversized_limit_is_capped_not_rejected()
    {
        (await Client.GetAsync("/api/history?limit=100000")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
