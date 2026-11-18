using System.Text.Json.Nodes;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Export;
using BrewTrack.Api.Platform.Undo;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Brews;

/// <summary>
/// Reverses fermenter audit rows. A row can be reversed only if it is still exactly as the command left it.
/// Undoing a create removes the row (nothing can depend on it, which is checked), and the redo puts it back.
/// </summary>
public sealed class FermenterUndoHandler(BrewTrackDb db) : IEntityUndoHandler
{
    public string EntityType => "fermenter";

    public async Task<string?> CheckAsync(AuditRecord original, CancellationToken cancellationToken)
    {
        var current = await db.Fermenters.AsNoTracking().FirstOrDefaultAsync(x => x.Id == original.EntityId, cancellationToken);

        if (original.After is null)
        {
            // Undoing a removal: the row must still be absent.
            return current is null ? null : "This fermenter exists again.";
        }
        if (current is null) return "This fermenter no longer exists.";
        if (!RowJson.SameContent(RowJson.Fermenter(current), original.After)) return $"{current.Name} has been changed since.";

        if (original.Before is null &&
            await db.Brews.AnyAsync(x => x.FermenterId == original.EntityId, cancellationToken))
            return $"Brews have been planned in {current.Name} since.";

        // The restored state must not clash with another active fermenter of the same name.
        if (original.Before is { } before && before["retired_at"] is null)
        {
            var name = before["name"]!.GetValue<string>().ToLowerInvariant();
            if (await db.Fermenters.AnyAsync(x => x.RetiredAt == null && x.Id != original.EntityId && x.Name.ToLower() == name, cancellationToken))
                return $"Another active fermenter is now called {before["name"]!.GetValue<string>()}.";
        }
        return null;
    }

    public async Task ApplyAsync(AuditRecord original, CommandScope scope, CancellationToken cancellationToken)
    {
        if (original.After is null)
        {
            var restored = new FermenterRow { Name = "", Type = "" };
            RowJson.ApplyFermenter(original.Before!, restored, includeIdentity: true);
            restored.UpdatedAt = RowJson.Micro(scope.At);
            db.Fermenters.Add(restored);
            scope.Record("fermenter", restored.Id, AuditActions.Create, null, RowJson.Fermenter(restored));
            return;
        }

        var row = await db.Fermenters.FirstAsync(x => x.Id == original.EntityId, cancellationToken);
        var snapshotBefore = RowJson.Fermenter(row);
        if (original.Before is null)
        {
            db.Fermenters.Remove(row);
            scope.Record("fermenter", row.Id, AuditActions.Delete, snapshotBefore, null);
            return;
        }

        RowJson.ApplyFermenter(original.Before, row, includeIdentity: false);
        row.UpdatedAt = RowJson.Micro(scope.At);
        var after = RowJson.Fermenter(row);
        scope.Record("fermenter", row.Id,
            RowJson.ActionFor(snapshotBefore, after, "retired_at", AuditActions.Retire, AuditActions.Restore), snapshotBefore, after);
    }
}

/// <summary>Reverses brew audit rows. Undoing a create soft-deletes the brew, and the redo restores it.</summary>
public sealed class BrewUndoHandler(BrewTrackDb db, BrewSupport support) : IEntityUndoHandler
{
    public string EntityType => "brew";

    public async Task<string?> CheckAsync(AuditRecord original, CancellationToken cancellationToken)
    {
        var current = await db.Brews.AsNoTracking().FirstOrDefaultAsync(x => x.Id == original.EntityId, cancellationToken);
        if (current is null || original.After is null) return "This brew cannot be undone.";
        return RowJson.SameContent(RowJson.Brew(current), original.After) ? null : $"{current.Name} has been changed since.";
    }

    public async Task ApplyAsync(AuditRecord original, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await db.Brews.FirstAsync(x => x.Id == original.EntityId, cancellationToken);
        var snapshotBefore = RowJson.Brew(row);

        if (original.Before is null)
        {
            row.DeletedAt = RowJson.Micro(scope.At);
        }
        else
        {
            RowJson.ApplyBrew(original.Before, row, includeIdentity: false);
        }
        row.UpdatedAt = RowJson.Micro(scope.At);

        var after = RowJson.Brew(row);
        scope.Record("brew", row.Id,
            RowJson.ActionFor(snapshotBefore, after, "deleted_at", AuditActions.Delete, AuditActions.Restore), snapshotBefore, after);

        // Putting a brew back (undo of a delete, redo of a move) can recreate an overlap, which is worth saying.
        await support.WarnOverlapsAsync(scope, row, cancellationToken);
    }
}

/// <summary>Export, validation and import of the <c>fermenter</c> table (Data Model, section 9).</summary>
public sealed class FermenterExportTable : IExportTable
{
    public string Name => "fermenter";

    public async Task<JsonArray> ExportAsync(BrewTrackDb db, CancellationToken cancellationToken)
    {
        var rows = await db.Fermenters.AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt).ToListAsync(cancellationToken);
        return new JsonArray(rows.Select(r => (JsonNode)RowJson.Fermenter(r)).ToArray());
    }

    public IReadOnlyList<string> Validate(JsonArray rows)
    {
        var problems = new List<string>();
        var ids = new HashSet<string>();
        var activeNames = new HashSet<string>();
        for (var i = 0; i < rows.Count; i++)
        {
            var label = $"fermenter[{i}]";
            if (rows[i] is not JsonObject row) { problems.Add($"{label} is not an object."); continue; }
            if (!ExportChecks.Guid(row["id"], out var id)) problems.Add($"{label}.id must be a uuid.");
            else if (!ids.Add(id)) problems.Add($"{label}.id {id} is repeated.");
            var name = ExportChecks.Text(row["name"], label, "name", problems);
            ExportChecks.Text(row["type"], label, "type", problems);
            if (!ExportChecks.Number(row["capacity_l"], out var capacity) || capacity <= 0) problems.Add($"{label}.capacity_l must be more than 0.");
            if (!ExportChecks.Bool(row["pressure_capable"])) problems.Add($"{label}.pressure_capable must be true or false.");
            if (!ExportChecks.Bool(row["temp_controlled"])) problems.Add($"{label}.temp_controlled must be true or false.");
            if (!ExportChecks.Integer(row["sort_order"], out _)) problems.Add($"{label}.sort_order must be a whole number.");
            if (!ExportChecks.Stamp(row["created_at"], required: true)) problems.Add($"{label}.created_at must be an ISO 8601 timestamp.");
            if (!ExportChecks.Stamp(row["updated_at"], required: true)) problems.Add($"{label}.updated_at must be an ISO 8601 timestamp.");
            if (!ExportChecks.Stamp(row["retired_at"], required: false)) problems.Add($"{label}.retired_at must be a timestamp or null.");
            if (name is not null && row["retired_at"] is null && !activeNames.Add(name.ToLowerInvariant()))
                problems.Add($"{label}.name \"{name}\" is used by another active fermenter.");
        }
        return problems;
    }

    public Task ClearAsync(BrewTrackDb db, CancellationToken cancellationToken) => db.Fermenters.ExecuteDeleteAsync(cancellationToken);

    public async Task InsertAsync(BrewTrackDb db, JsonArray rows, CancellationToken cancellationToken)
    {
        foreach (var node in rows)
        {
            var row = new FermenterRow { Name = "", Type = "" };
            RowJson.ApplyFermenter(node!, row, includeIdentity: true);
            db.Fermenters.Add(row);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<int> CountAsync(BrewTrackDb db, CancellationToken cancellationToken) => db.Fermenters.CountAsync(cancellationToken);
}

public sealed class BrewExportTable : IExportTable
{
    public string Name => "brew";

    public async Task<JsonArray> ExportAsync(BrewTrackDb db, CancellationToken cancellationToken)
    {
        var rows = await db.Brews.AsNoTracking().OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        return new JsonArray(rows.Select(r => (JsonNode)RowJson.Brew(r)).ToArray());
    }

    public IReadOnlyList<string> Validate(JsonArray rows)
    {
        var problems = new List<string>();
        var ids = new HashSet<string>();
        for (var i = 0; i < rows.Count; i++)
        {
            var label = $"brew[{i}]";
            if (rows[i] is not JsonObject row) { problems.Add($"{label} is not an object."); continue; }
            if (!ExportChecks.Guid(row["id"], out var id)) problems.Add($"{label}.id must be a uuid.");
            else if (!ids.Add(id)) problems.Add($"{label}.id {id} is repeated.");
            ExportChecks.Text(row["name"], label, "name", problems);
            if (row["colour"] is not JsonValue c || !c.TryGetValue<string>(out var colour) || !BrewRules.IsColour(colour))
                problems.Add($"{label}.colour must look like #3A86FF.");
            if (row["source"] is not JsonValue s || !s.TryGetValue<string>(out var source) ||
                (source != BrewSources.Planned && source != BrewSources.FromBatch))
                problems.Add($"{label}.source must be planned or from_batch.");

            var hasFermenter = row["fermenter_id"] is not null;
            var hasStart = row["start_week"] is not null;
            var hasDuration = row["duration_weeks"] is not null;
            if (hasFermenter != hasStart || hasStart != hasDuration)
                problems.Add($"{label} has only part of a slot: fermenter_id, start_week and duration_weeks go together.");
            if (hasFermenter && !ExportChecks.Guid(row["fermenter_id"], out _)) problems.Add($"{label}.fermenter_id must be a uuid.");
            if (hasStart)
            {
                if (row["start_week"] is JsonValue sw && sw.TryGetValue<string>(out var text) &&
                    DateOnly.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var date))
                {
                    if (date.DayOfWeek != DayOfWeek.Monday) problems.Add($"{label}.start_week {text} is not a Monday.");
                }
                else problems.Add($"{label}.start_week must be a date like 2026-11-23.");
            }
            if (hasDuration && (!ExportChecks.Integer(row["duration_weeks"], out var weeks) || weeks < 1))
                problems.Add($"{label}.duration_weeks must be 1 or more.");
            if (row["volume_l"] is not null && (!ExportChecks.Number(row["volume_l"], out var v) || v <= 0))
                problems.Add($"{label}.volume_l must be more than 0.");
            if (!ExportChecks.Stamp(row["created_at"], required: true)) problems.Add($"{label}.created_at must be an ISO 8601 timestamp.");
            if (!ExportChecks.Stamp(row["updated_at"], required: true)) problems.Add($"{label}.updated_at must be an ISO 8601 timestamp.");
            if (!ExportChecks.Stamp(row["deleted_at"], required: false)) problems.Add($"{label}.deleted_at must be a timestamp or null.");
        }
        return problems;
    }

    public Task ClearAsync(BrewTrackDb db, CancellationToken cancellationToken) => db.Brews.ExecuteDeleteAsync(cancellationToken);

    public async Task InsertAsync(BrewTrackDb db, JsonArray rows, CancellationToken cancellationToken)
    {
        foreach (var node in rows)
        {
            var row = new BrewRow { Name = "", Colour = "" };
            RowJson.ApplyBrew(node!, row, includeIdentity: true);
            db.Brews.Add(row);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<int> CountAsync(BrewTrackDb db, CancellationToken cancellationToken) => db.Brews.CountAsync(cancellationToken);
}

/// <summary>Small value checks used by the table validators. They work on parsed documents and on nodes built in code.</summary>
public static class ExportChecks
{
    public static bool Guid(JsonNode? n, out string value)
    {
        value = "";
        if (n is JsonValue v && v.TryGetValue<string>(out var s) && System.Guid.TryParse(s, out var g)) { value = g.ToString(); return true; }
        return false;
    }

    public static string? Text(JsonNode? n, string label, string field, List<string> problems)
    {
        if (n is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s)) return s;
        problems.Add($"{label}.{field} is required.");
        return null;
    }

    public static bool Bool(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out _);

    public static bool Number(JsonNode? n, out double value)
    {
        value = 0;
        return n is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number
            && System.Text.Json.JsonSerializer.SerializeToElement(v).TryGetDouble(out value);
    }

    public static bool Integer(JsonNode? n, out int value)
    {
        value = 0;
        return n is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number
            && System.Text.Json.JsonSerializer.SerializeToElement(v).TryGetInt32(out value);
    }

    public static bool Stamp(JsonNode? n, bool required)
    {
        if (n is null) return !required;
        return n is JsonValue v && v.TryGetValue<string>(out var s)
            && DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out _);
    }
}
