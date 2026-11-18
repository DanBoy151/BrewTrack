using System.Text.Json.Nodes;
using BrewTrack.Api.Platform.Commands;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace BrewTrack.Api.Persistence;

/// <summary>One database transaction per command, covering the change and its audit rows.</summary>
public sealed class EfUnitOfWork(BrewTrackDb db) : IUnitOfWork
{
    private IDbContextTransaction? _transaction;

    public async Task BeginAsync(CancellationToken cancellationToken) =>
        _transaction = await db.Database.BeginTransactionAsync(cancellationToken);

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        await db.SaveChangesAsync(cancellationToken);
        if (_transaction is not null) await _transaction.CommitAsync(cancellationToken);
    }

    public async Task RollbackAsync(CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        if (_transaction is not null) await _transaction.RollbackAsync(cancellationToken);
    }
}

public sealed class EfAuditStore(BrewTrackDb db) : IAuditStore
{
    public Task<bool> CommandExistsAsync(Guid commandId, CancellationToken cancellationToken) =>
        db.AuditLog.AnyAsync(x => x.CommandId == commandId, cancellationToken);

    public async Task<IReadOnlyList<AuditRecord>> GetCommandRowsAsync(Guid commandId, CancellationToken cancellationToken)
    {
        var rows = await db.AuditLog.AsNoTracking()
            .Where(x => x.CommandId == commandId)
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);
        return rows.Select(ToRecord).ToList();
    }

    public void Add(AuditRecord record) =>
        db.AuditLog.Add(new AuditLogRow
        {
            At = record.At,
            CommandId = record.CommandId,
            UndoOf = record.UndoOf,
            Command = record.Command,
            EntityType = record.EntityType,
            EntityId = record.EntityId,
            Action = record.Action,
            Before = record.Before?.ToJsonString(),
            After = record.After?.ToJsonString(),
        });

    public static AuditRecord ToRecord(AuditLogRow r) => new(
        r.Id, r.At, r.CommandId, r.UndoOf, r.Command, r.EntityType, r.EntityId, r.Action,
        r.Before is null ? null : JsonNode.Parse(r.Before),
        r.After is null ? null : JsonNode.Parse(r.After));
}
