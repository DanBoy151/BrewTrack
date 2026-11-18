using System.Text.Json;
using System.Text.Json.Nodes;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Platform.Audit;

public sealed record HistoryEntry(
    long Id, DateTimeOffset At, Guid CommandId, Guid? UndoOf, string Command,
    string EntityType, Guid EntityId, string Action, string Summary, bool Undone);

public sealed record HistoryPage(IReadOnlyList<HistoryEntry> Items, long? NextBefore);

public sealed record HistoryRowDetail(
    long Id, string EntityType, Guid EntityId, string Action, string Summary, JsonElement? Before, JsonElement? After);

public sealed record HistoryCommandDetail(
    Guid CommandId, Guid? UndoOf, string Command, DateTimeOffset At, bool Undone, IReadOnlyList<HistoryRowDetail> Rows);

/// <summary>Builds the readable one-line description of an audit row (API Outline, decision A8).</summary>
public static class HistorySummary
{
    /// <param name="fermenterNames">Fermenter names by id, so a move reads "from Bucket A to Conical 2". Names are looked up
    /// when the history is read, not stored in the snapshots, so renaming a fermenter never makes an undo look stale.</param>
    public static string Build(AuditRecord row, IReadOnlyDictionary<Guid, string>? fermenterNames = null)
    {
        var text = row.EntityType switch
        {
            "setting" => Setting(row),
            "brew" => Brew(row, fermenterNames),
            "fermenter" => Fermenter(row),
            _ => $"{Humanise(row.Command)}: {row.Action} {row.EntityType}",
        };
        return row.UndoOf is null ? text : $"Undid: {text}";
    }

    private static string Fermenter(AuditRecord row)
    {
        var name = (row.After ?? row.Before)?["name"]?.GetValue<string>() ?? "fermenter";
        if (row.Command == "ReorderFermenters") return $"Reordered fermenters ({name} moved)";
        return row.Action switch
        {
            AuditActions.Create => $"Added fermenter {name}",
            AuditActions.Retire => $"Retired fermenter {name}",
            AuditActions.Restore => $"Restored fermenter {name}",
            AuditActions.Delete => $"Removed fermenter {name}",
            _ => $"Edited fermenter {name}",
        };
    }

    private static string Brew(AuditRecord row, IReadOnlyDictionary<Guid, string>? fermenterNames)
    {
        var name = (row.After ?? row.Before)?["name"]?.GetValue<string>() ?? "brew";
        switch (row.Action)
        {
            case AuditActions.Create: return $"Created brew {name}";
            case AuditActions.Delete: return $"Deleted brew {name}";
            case AuditActions.Restore: return $"Restored brew {name}";
        }

        var from = Place(row.Before, fermenterNames);
        var to = Place(row.After, fermenterNames);
        return row.Command switch
        {
            "MoveBrew" => $"Moved {name} from {from} to {to}",
            "ResizeBrew" => $"Resized {name} from {from} to {to}",
            "UnscheduleBrew" => $"Moved {name} to unscheduled",
            _ => to == "unscheduled" && from != "unscheduled" ? $"Moved {name} to unscheduled" : $"Edited brew {name}",
        };
    }

    /// <summary>"Conical 2 W48–W50", or "unscheduled" for a brew with no slot.</summary>
    private static string Place(JsonNode? brew, IReadOnlyDictionary<Guid, string>? fermenterNames)
    {
        if (brew?["start_week"] is not { } start || brew["duration_weeks"] is not { } weeks) return "unscheduled";
        var span = Brews.BrewRules.SpanLabel(
            DateOnly.ParseExact(start.GetValue<string>(), "yyyy-MM-dd"), weeks.GetValue<int>());
        string? fermenter = null;
        if (brew["fermenter_id"] is { } id && Guid.TryParse(id.GetValue<string>(), out var fermenterId))
            fermenterNames?.TryGetValue(fermenterId, out fermenter);
        return fermenter is null ? span : $"{fermenter} {span}";
    }

    private static string Setting(AuditRecord row)
    {
        var key = (row.After ?? row.Before)?["key"]?.GetValue<string>() ?? "setting";
        var before = Show(row.Before?["value"]);
        var after = Show(row.After?["value"]);
        return row.Action == AuditActions.Create
            ? $"Set {key} to {after}"
            : $"Changed {key} from {before} to {after}";
    }

    private static string Show(JsonNode? node) => node switch
    {
        null => "nothing",
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        _ => node.ToJsonString(),
    };

    private static string Humanise(string command)
    {
        var chars = new List<char>();
        for (var i = 0; i < command.Length; i++)
        {
            if (i > 0 && char.IsUpper(command[i])) chars.Add(' ');
            chars.Add(i == 0 ? command[i] : char.ToLowerInvariant(command[i]));
        }
        return new string(chars.ToArray());
    }
}

public sealed class HistoryService(BrewTrackDb db)
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;

    public async Task<HistoryPage> GetPageAsync(
        string? entityType, Guid? entityId, Guid? commandId, long? before, int? limit, CancellationToken cancellationToken)
    {
        var take = Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit);
        var query = db.AuditLog.AsNoTracking().AsQueryable();
        if (!string.IsNullOrEmpty(entityType)) query = query.Where(x => x.EntityType == entityType);
        if (entityId is not null) query = query.Where(x => x.EntityId == entityId);
        if (commandId is not null) query = query.Where(x => x.CommandId == commandId);
        if (before is not null) query = query.Where(x => x.Id < before);

        var rows = await query.OrderByDescending(x => x.Id).Take(take).ToListAsync(cancellationToken);
        var records = rows.Select(EfAuditStore.ToRecord).ToList();
        var undone = await ResolveUndoneAsync(records.Select(r => r.CommandId).Distinct().ToList(), cancellationToken);
        var names = await FermenterNamesAsync(cancellationToken);

        var items = records
            .Select(r => new HistoryEntry(r.Id, r.At, r.CommandId, r.UndoOf, r.Command, r.EntityType, r.EntityId,
                r.Action, HistorySummary.Build(r, names), undone.Contains(r.CommandId)))
            .ToList();
        return new HistoryPage(items, rows.Count == take ? rows[^1].Id : null);
    }

    public async Task<HistoryCommandDetail> GetCommandAsync(Guid commandId, CancellationToken cancellationToken)
    {
        var rows = await db.AuditLog.AsNoTracking().Where(x => x.CommandId == commandId)
            .OrderBy(x => x.Id).ToListAsync(cancellationToken);
        if (rows.Count == 0) throw AppException.NotFound("No command with that id.");

        var records = rows.Select(EfAuditStore.ToRecord).ToList();
        var undone = await ResolveUndoneAsync([commandId], cancellationToken);
        var first = records[0];
        var names = await FermenterNamesAsync(cancellationToken);
        var details = records.Select(r => new HistoryRowDetail(r.Id, r.EntityType, r.EntityId, r.Action,
            HistorySummary.Build(r, names), ToElement(r.Before), ToElement(r.After))).ToList();
        return new HistoryCommandDetail(commandId, first.UndoOf, first.Command, first.At, undone.Contains(commandId), details);
    }

    /// <summary>
    /// A command is undone if some undo of it is itself still in force. A redo is an undo of the undo,
    /// so the original counts as done again once its undo has been undone.
    /// </summary>
    private async Task<HashSet<Guid>> ResolveUndoneAsync(IReadOnlyCollection<Guid> commandIds, CancellationToken cancellationToken)
    {
        var undoers = new Dictionary<Guid, HashSet<Guid>>();
        var frontier = commandIds.ToList();
        var seen = new HashSet<Guid>(frontier);
        while (frontier.Count > 0)
        {
            var pairs = await db.AuditLog.AsNoTracking()
                .Where(x => x.UndoOf != null && frontier.Contains(x.UndoOf.Value))
                .Select(x => new { Target = x.UndoOf!.Value, x.CommandId })
                .Distinct()
                .ToListAsync(cancellationToken);
            var next = new List<Guid>();
            foreach (var p in pairs)
            {
                if (!undoers.TryGetValue(p.Target, out var set)) undoers[p.Target] = set = [];
                set.Add(p.CommandId);
                if (seen.Add(p.CommandId)) next.Add(p.CommandId);
            }
            frontier = next;
        }

        var memo = new Dictionary<Guid, bool>();
        bool IsUndone(Guid id)
        {
            if (memo.TryGetValue(id, out var known)) return known;
            var result = undoers.TryGetValue(id, out var set) && set.Any(u => !IsUndone(u));
            memo[id] = result;
            return result;
        }
        return commandIds.Where(IsUndone).ToHashSet();
    }

    private async Task<Dictionary<Guid, string>> FermenterNamesAsync(CancellationToken cancellationToken) =>
        await db.Fermenters.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);

    private static JsonElement? ToElement(JsonNode? node) =>
        node is null ? null : JsonSerializer.SerializeToElement(node);
}
