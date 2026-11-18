using System.Text.Json.Nodes;

namespace BrewTrack.Api.Platform.Commands;

/// <summary>A user edit. Each command is one transaction: validate, apply, write the audit rows, return warnings (API Outline, section 1).</summary>
public interface ICommand<TResult>;

public interface ICommandHandler<in TCommand, TResult> where TCommand : ICommand<TResult>
{
    Task<TResult> HandleAsync(TCommand command, CommandScope scope, CancellationToken cancellationToken);
}

/// <summary>Optional per-command input validation. Returns field name to messages; empty means valid.</summary>
public interface IValidator<in T>
{
    IReadOnlyDictionary<string, string[]> Validate(T instance);
}

/// <summary>A condition that did not stop the command but that the user should see (for example an overlap).</summary>
public sealed record Warning(
    string Code,
    string Message,
    string? EntityType = null,
    Guid? EntityId = null,
    IReadOnlyList<Guid>? RelatedIds = null);

/// <summary>What every write returns (API Outline, section 2.2).</summary>
public sealed record CommandEnvelope<T>(Guid CommandId, T Data, IReadOnlyList<Warning> Warnings);

public static class AuditActions
{
    public const string Create = "create";
    public const string Update = "update";
    public const string Delete = "delete";
    public const string Retire = "retire";
    public const string Restore = "restore";
}

/// <summary>One row of the permanent audit log, independent of how it is stored.</summary>
public sealed record AuditRecord(
    long Id,
    DateTimeOffset At,
    Guid CommandId,
    Guid? UndoOf,
    string Command,
    string EntityType,
    Guid EntityId,
    string Action,
    JsonNode? Before,
    JsonNode? After);

/// <summary>Reads and appends audit rows. The EF implementation writes in the same transaction as the change.</summary>
public interface IAuditStore
{
    Task<bool> CommandExistsAsync(Guid commandId, CancellationToken cancellationToken);

    Task<IReadOnlyList<AuditRecord>> GetCommandRowsAsync(Guid commandId, CancellationToken cancellationToken);

    void Add(AuditRecord record);
}

/// <summary>The transaction around one command.</summary>
public interface IUnitOfWork
{
    Task BeginAsync(CancellationToken cancellationToken);

    /// <summary>Saves pending changes (including audit rows) and commits.</summary>
    Task CommitAsync(CancellationToken cancellationToken);

    Task RollbackAsync(CancellationToken cancellationToken);
}
