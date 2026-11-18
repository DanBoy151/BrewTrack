using System.Text.Json.Nodes;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Undo;

namespace BrewTrack.UnitTests.Platform;

/// <summary>Records every step so tests can assert the order of the pipeline.</summary>
public sealed class FakeUnitOfWork(List<string> log) : IUnitOfWork
{
    public Task BeginAsync(CancellationToken cancellationToken) { log.Add("begin"); return Task.CompletedTask; }

    public Task CommitAsync(CancellationToken cancellationToken) { log.Add("commit"); return Task.CompletedTask; }

    public Task RollbackAsync(CancellationToken cancellationToken) { log.Add("rollback"); return Task.CompletedTask; }
}

public sealed class FakeAuditStore(List<string> log) : IAuditStore
{
    private long _nextId = 1;

    public List<AuditRecord> Rows { get; } = [];

    public Task<bool> CommandExistsAsync(Guid commandId, CancellationToken cancellationToken)
    {
        log.Add("exists-check");
        return Task.FromResult(Rows.Any(r => r.CommandId == commandId));
    }

    public Task<IReadOnlyList<AuditRecord>> GetCommandRowsAsync(Guid commandId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AuditRecord>>(Rows.Where(r => r.CommandId == commandId).OrderBy(r => r.Id).ToList());

    public void Add(AuditRecord record)
    {
        log.Add("audit");
        Rows.Add(record with { Id = _nextId++ });
    }
}

public sealed record TestCommand(string Value, bool Fail = false, bool Warn = false) : ICommand<string>;

public sealed class TestCommandHandler(List<string> log) : ICommandHandler<TestCommand, string>
{
    public Task<string> HandleAsync(TestCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        log.Add("handler");
        scope.Record("thing", Guid.Parse("00000000-0000-0000-0000-000000000001"), AuditActions.Update,
            new JsonObject { ["v"] = "old" }, new JsonObject { ["v"] = command.Value });
        if (command.Warn) scope.Warn(new Warning("TEST_WARNING", "Heads up."));
        if (command.Fail) throw new InvalidOperationException("handler failed");
        return Task.FromResult(command.Value);
    }
}

public sealed class TestCommandValidator(List<string> log) : IValidator<TestCommand>
{
    public IReadOnlyDictionary<string, string[]> Validate(TestCommand instance)
    {
        log.Add("validate");
        return string.IsNullOrWhiteSpace(instance.Value)
            ? new Dictionary<string, string[]> { ["value"] = ["Required."] }
            : new Dictionary<string, string[]>();
    }
}

/// <summary>An in-memory entity for exercising undo without a database.</summary>
public sealed class FakeEntityUndoHandler(Dictionary<Guid, string> state) : IEntityUndoHandler
{
    public string EntityType => "thing";

    public List<string> Applied { get; } = [];

    public Task<string?> CheckAsync(AuditRecord original, CancellationToken cancellationToken)
    {
        var expected = original.After!["v"]!.GetValue<string>();
        return Task.FromResult<string?>(state[original.EntityId] == expected ? null : "Changed since.");
    }

    public Task ApplyAsync(AuditRecord original, CommandScope scope, CancellationToken cancellationToken)
    {
        var before = state[original.EntityId];
        state[original.EntityId] = original.Before!["v"]!.GetValue<string>();
        Applied.Add($"{before}->{state[original.EntityId]}");
        scope.Record("thing", original.EntityId, AuditActions.Update,
            new JsonObject { ["v"] = before }, new JsonObject { ["v"] = state[original.EntityId] });
        return Task.CompletedTask;
    }
}
