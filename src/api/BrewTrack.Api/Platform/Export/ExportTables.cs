using System.Globalization;
using System.Text.Json.Nodes;
using BrewTrack.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Platform.Export;

/// <summary>
/// One table in the export (Data Model, section 9). Each module adds its tables by registering one of these.
/// Registration order is the insert order, so a parent table is registered before its children.
/// </summary>
public interface IExportTable
{
    string Name { get; }

    Task<JsonArray> ExportAsync(BrewTrackDb db, CancellationToken cancellationToken);

    /// <summary>Returns problems found in the rows, empty when valid.</summary>
    IReadOnlyList<string> Validate(JsonArray rows);

    Task ClearAsync(BrewTrackDb db, CancellationToken cancellationToken);

    Task InsertAsync(BrewTrackDb db, JsonArray rows, CancellationToken cancellationToken);

    Task<int> CountAsync(BrewTrackDb db, CancellationToken cancellationToken);
}

/// <summary>The audit log travels with the export so history survives a restore.</summary>
public sealed class AuditLogExportTable : IExportTable
{
    private static readonly string[] Actions = ["create", "update", "delete", "retire", "restore"];

    public string Name => "audit_log";

    public async Task<JsonArray> ExportAsync(BrewTrackDb db, CancellationToken cancellationToken)
    {
        var rows = await db.AuditLog.AsNoTracking().OrderBy(x => x.Id).ToListAsync(cancellationToken);
        var array = new JsonArray();
        foreach (var r in rows)
        {
            array.Add(new JsonObject
            {
                ["id"] = r.Id,
                ["at"] = r.At.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                ["command_id"] = r.CommandId,
                ["undo_of"] = r.UndoOf,
                ["command"] = r.Command,
                ["entity_type"] = r.EntityType,
                ["entity_id"] = r.EntityId,
                ["action"] = r.Action,
                ["before"] = r.Before is null ? null : JsonNode.Parse(r.Before),
                ["after"] = r.After is null ? null : JsonNode.Parse(r.After),
            });
        }
        return array;
    }

    public IReadOnlyList<string> Validate(JsonArray rows)
    {
        var problems = new List<string>();
        var ids = new HashSet<long>();
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i] is not JsonObject row) { problems.Add($"audit_log[{i}] is not an object."); continue; }
            var label = $"audit_log[{i}]";
            if (!TryLong(row["id"], out var id)) problems.Add($"{label}.id must be a whole number.");
            else if (!ids.Add(id)) problems.Add($"{label}.id {id} is repeated.");
            if (!TryDate(row["at"], out _)) problems.Add($"{label}.at must be an ISO 8601 timestamp.");
            if (!TryGuid(row["command_id"], out _)) problems.Add($"{label}.command_id must be a uuid.");
            if (row["undo_of"] is not null && !TryGuid(row["undo_of"], out _)) problems.Add($"{label}.undo_of must be a uuid or null.");
            if (!TryString(row["command"], out _)) problems.Add($"{label}.command is required.");
            if (!TryString(row["entity_type"], out _)) problems.Add($"{label}.entity_type is required.");
            if (!TryGuid(row["entity_id"], out _)) problems.Add($"{label}.entity_id must be a uuid.");
            if (!TryString(row["action"], out var action) || !Actions.Contains(action)) problems.Add($"{label}.action is not valid.");
        }
        return problems;
    }

    public Task ClearAsync(BrewTrackDb db, CancellationToken cancellationToken) =>
        db.AuditLog.ExecuteDeleteAsync(cancellationToken);

    public async Task InsertAsync(BrewTrackDb db, JsonArray rows, CancellationToken cancellationToken)
    {
        foreach (var node in rows)
        {
            var row = node!.AsObject();
            db.AuditLog.Add(new AuditLogRow
            {
                Id = row["id"]!.GetValue<long>(),
                At = DateTimeOffset.Parse(row["at"]!.GetValue<string>(), CultureInfo.InvariantCulture).ToUniversalTime(),
                CommandId = Guid.Parse(row["command_id"]!.GetValue<string>()),
                UndoOf = row["undo_of"] is null ? null : Guid.Parse(row["undo_of"]!.GetValue<string>()),
                Command = row["command"]!.GetValue<string>(),
                EntityType = row["entity_type"]!.GetValue<string>(),
                EntityId = Guid.Parse(row["entity_id"]!.GetValue<string>()),
                Action = row["action"]!.GetValue<string>(),
                Before = row["before"]?.ToJsonString(),
                After = row["after"]?.ToJsonString(),
            });
        }
        await db.SaveChangesAsync(cancellationToken);
        // Keep new audit rows numbering on from the restored ones.
        await db.Database.ExecuteSqlRawAsync(
            "SELECT setval(pg_get_serial_sequence('audit_log', 'id'), COALESCE((SELECT MAX(id) FROM audit_log), 0) + 1, false)",
            cancellationToken);
    }

    public Task<int> CountAsync(BrewTrackDb db, CancellationToken cancellationToken) =>
        db.AuditLog.CountAsync(cancellationToken);

    private static bool TryLong(JsonNode? n, out long value)
    {
        value = 0;
        // Goes through JsonElement so it works for parsed documents and for values built in code alike.
        return n is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number
            && System.Text.Json.JsonSerializer.SerializeToElement(v).TryGetInt64(out value);
    }

    private static bool TryString(JsonNode? n, out string value)
    {
        value = "";
        if (n is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s)) { value = s; return true; }
        return false;
    }

    private static bool TryGuid(JsonNode? n, out Guid value)
    {
        value = default;
        return n is JsonValue v && v.TryGetValue<string>(out var s) && Guid.TryParse(s, out value);
    }

    private static bool TryDate(JsonNode? n, out DateTimeOffset value)
    {
        value = default;
        return n is JsonValue v && v.TryGetValue<string>(out var s)
            && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }
}
