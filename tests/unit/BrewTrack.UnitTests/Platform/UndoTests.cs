using BrewTrack.Api.Common;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Undo;
using BrewTrack.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace BrewTrack.UnitTests.Platform;

public class UndoTests
{
    private static readonly Guid ThingId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private readonly List<string> _log = [];
    private readonly FakeAuditStore _audit;
    private readonly Dictionary<Guid, string> _state = new() { [ThingId] = "old" };
    private readonly FakeEntityUndoHandler _entity;
    private readonly CommandExecutor _executor;

    public UndoTests()
    {
        _audit = new FakeAuditStore(_log);
        _entity = new FakeEntityUndoHandler(_state);
        var services = new ServiceCollection();
        services.AddSingleton<ICommandHandler<TestCommand, string>>(new TestCommandHandler(_log));
        services.AddSingleton<ICommandHandler<UndoCommand, UndoResult>>(new UndoHandler(_audit, [_entity]));
        _executor = new CommandExecutor(services.BuildServiceProvider(), new FakeUnitOfWork(_log), _audit, new FakeClock());
    }

    /// <summary>Runs a command and applies its change to the fake state, as a real handler would.</summary>
    private async Task<Guid> ChangeToAsync(string value)
    {
        var result = await _executor.ExecuteAsync<TestCommand, string>(new TestCommand(value));
        _state[ThingId] = value;
        return result.CommandId;
    }

    [Fact]
    public async Task Undo_restores_the_before_snapshot()
    {
        var change = await ChangeToAsync("new");

        var undo = await _executor.ExecuteAsync<UndoCommand, UndoResult>(new UndoCommand(change));

        _state[ThingId].ShouldBe("old");
        undo.Data.UndoneCommandId.ShouldBe(change);
        undo.Data.RowsReverted.ShouldBe(1);
    }

    [Fact]
    public async Task Undo_is_recorded_as_a_new_command_that_points_at_the_original()
    {
        var change = await ChangeToAsync("new");

        var undo = await _executor.ExecuteAsync<UndoCommand, UndoResult>(new UndoCommand(change));

        undo.CommandId.ShouldNotBe(change);
        var row = _audit.Rows.Single(r => r.CommandId == undo.CommandId);
        row.UndoOf.ShouldBe(change);
        row.Command.ShouldBe("Undo");
    }

    [Fact]
    public async Task Redo_is_an_undo_of_the_undo()
    {
        var change = await ChangeToAsync("new");
        var undo = await _executor.ExecuteAsync<UndoCommand, UndoResult>(new UndoCommand(change));

        var redo = await _executor.ExecuteAsync<UndoCommand, UndoResult>(new UndoCommand(undo.CommandId));

        _state[ThingId].ShouldBe("new");
        _audit.Rows.Single(r => r.CommandId == redo.CommandId).UndoOf.ShouldBe(undo.CommandId);
    }

    [Fact]
    public async Task Undo_is_refused_when_the_row_changed_since_and_nothing_is_applied()
    {
        var change = await ChangeToAsync("new");
        _state[ThingId] = "someone else's edit";

        var ex = await Should.ThrowAsync<AppException>(() => _executor.ExecuteAsync<UndoCommand, UndoResult>(new UndoCommand(change)));

        ex.Code.ShouldBe("UNDO_CONFLICT");
        ex.Status.ShouldBe(409);
        ex.Errors!.Keys.ShouldContain($"thing:{ThingId}");
        _state[ThingId].ShouldBe("someone else's edit");
        _entity.Applied.ShouldBeEmpty();
        _log.ShouldContain("rollback");
    }

    [Fact]
    public async Task Undo_of_an_unknown_command_is_not_found()
    {
        var ex = await Should.ThrowAsync<AppException>(
            () => _executor.ExecuteAsync<UndoCommand, UndoResult>(new UndoCommand(Guid.NewGuid())));

        ex.Code.ShouldBe("NOT_FOUND");
        ex.Status.ShouldBe(404);
    }

    [Fact]
    public async Task Undo_is_refused_for_an_entity_type_with_no_undo_handler()
    {
        var id = Guid.NewGuid();
        var other = new CommandScope(id, "Other", DateTimeOffset.UtcNow, _audit);
        other.Record("mystery", Guid.NewGuid(), AuditActions.Update, null, null);

        var ex = await Should.ThrowAsync<AppException>(() => _executor.ExecuteAsync<UndoCommand, UndoResult>(new UndoCommand(id)));

        ex.Code.ShouldBe("UNDO_CONFLICT");
    }

    [Fact]
    public async Task A_command_that_changed_a_row_twice_is_unwound_in_reverse_order()
    {
        // Two audit rows in one command: old -> mid -> new. Undo must apply new->mid first, then mid->old.
        var id = Guid.NewGuid();
        var scope = new CommandScope(id, "Two", DateTimeOffset.UtcNow, _audit);
        scope.Record("thing", ThingId, AuditActions.Update,
            new System.Text.Json.Nodes.JsonObject { ["v"] = "old" }, new System.Text.Json.Nodes.JsonObject { ["v"] = "mid" });
        scope.Record("thing", ThingId, AuditActions.Update,
            new System.Text.Json.Nodes.JsonObject { ["v"] = "mid" }, new System.Text.Json.Nodes.JsonObject { ["v"] = "new" });
        _state[ThingId] = "new";

        await _executor.ExecuteAsync<UndoCommand, UndoResult>(new UndoCommand(id));

        _entity.Applied.ShouldBe(["new->mid", "mid->old"]);
        _state[ThingId].ShouldBe("old");
    }
}
