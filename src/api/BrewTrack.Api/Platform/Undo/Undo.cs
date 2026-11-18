using System.Text.Json;
using System.Text.Json.Nodes;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Settings;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Platform.Undo;

/// <summary>
/// Knows how to reverse the audit rows of one kind of entity. Each module that writes audit rows registers one
/// (Data Model, section 3.3). Undo applies the "before" snapshot, and is refused if the row has changed since.
/// </summary>
public interface IEntityUndoHandler
{
    string EntityType { get; }

    /// <summary>Returns null when the row can be reversed, otherwise the reason it cannot.</summary>
    Task<string?> CheckAsync(AuditRecord original, CancellationToken cancellationToken);

    Task ApplyAsync(AuditRecord original, CommandScope scope, CancellationToken cancellationToken);
}

/// <summary>Undo, or redo (which is an undo of the undo), one command (API Outline, section 2.5).</summary>
public sealed record UndoCommand(Guid TargetCommandId) : ICommand<UndoResult>;

public sealed record UndoResult(Guid UndoneCommandId, int RowsReverted);

public sealed class UndoHandler(IAuditStore auditStore, IEnumerable<IEntityUndoHandler> entityHandlers)
    : ICommandHandler<UndoCommand, UndoResult>
{
    public async Task<UndoResult> HandleAsync(UndoCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var rows = await auditStore.GetCommandRowsAsync(command.TargetCommandId, cancellationToken);
        if (rows.Count == 0) throw AppException.NotFound("No command with that id.");

        // Reverse order, so a command that changed a row twice unwinds correctly.
        var ordered = rows.OrderByDescending(r => r.Id).ToList();
        var handlers = entityHandlers.ToDictionary(h => h.EntityType);

        var conflicts = new Dictionary<string, string[]>();
        var checkedEntities = new HashSet<string>();
        foreach (var row in ordered)
        {
            var key = $"{row.EntityType}:{row.EntityId}";
            // Only the latest row for an entity is compared with the current state. Earlier rows for the same
            // entity are satisfied once the later ones have been reversed.
            if (!checkedEntities.Add(key)) continue;
            if (!handlers.TryGetValue(row.EntityType, out var handler))
            {
                conflicts[key] = [$"Undo is not supported for {row.EntityType}."];
                continue;
            }
            var reason = await handler.CheckAsync(row, cancellationToken);
            if (reason is not null) conflicts[key] = [reason];
        }

        if (conflicts.Count > 0)
        {
            throw AppException.Conflict("UNDO_CONFLICT", "Cannot undo",
                "Something this command changed has been changed since, so nothing was undone.", conflicts);
        }

        scope.MarkAsUndoOf(command.TargetCommandId);
        foreach (var row in ordered)
        {
            await handlers[row.EntityType].ApplyAsync(row, scope, cancellationToken);
        }
        return new UndoResult(command.TargetCommandId, ordered.Count);
    }
}

public sealed class SettingUndoHandler(BrewTrackDb db) : IEntityUndoHandler
{
    public string EntityType => "setting";

    public async Task<string?> CheckAsync(AuditRecord original, CancellationToken cancellationToken)
    {
        if (original.Before is null || original.After is null) return "This change cannot be undone.";
        var key = original.After["key"]!.GetValue<string>();
        var current = await db.Settings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == key, cancellationToken);
        if (current is null) return $"Setting {key} no longer exists.";
        return JsonNode.DeepEquals(JsonNode.Parse(current.Value), original.After["value"])
            ? null
            : $"Setting {key} has been changed since.";
    }

    public async Task ApplyAsync(AuditRecord original, CommandScope scope, CancellationToken cancellationToken)
    {
        var key = original.After!["key"]!.GetValue<string>();
        var row = await db.Settings.FirstAsync(x => x.Key == key, cancellationToken);
        var before = SettingsService.Snapshot(key, row.Value);
        row.Value = original.Before!["value"]!.ToJsonString();
        row.UpdatedAt = scope.At;
        scope.Record("setting", original.EntityId, AuditActions.Update, before,
            SettingsService.Snapshot(key, row.Value));
    }
}
