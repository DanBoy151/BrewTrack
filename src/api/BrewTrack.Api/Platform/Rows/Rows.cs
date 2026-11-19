using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Export;
using BrewTrack.Api.Platform.Undo;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Platform.Rows;

/// <summary>A row with a uuid key. The kegs and taps tables use the generic snapshot, undo and export code below.</summary>
public interface IRow
{
    Guid Id { get; set; }
}

/// <summary>A row with a name that must be unique among the rows that are not retired.</summary>
public interface IRetirable : IRow
{
    string Name { get; set; }

    DateTimeOffset? RetiredAt { get; set; }
}

/// <summary>A row that records when it was created and last changed. The change time is bookkeeping and is ignored when undo checks for staleness.</summary>
public interface IStamped
{
    DateTimeOffset CreatedAt { get; set; }

    DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>One column of a row: its snapshot name, the property behind it, and its kind.</summary>
public sealed record RowColumn(string Name, PropertyInfo Property, Type Kind, bool Nullable)
{
    public bool IsMondayDate => Kind == typeof(DateOnly) && Name.EndsWith("_week", StringComparison.Ordinal);
}

/// <summary>
/// The JSON form of a row for audit snapshots, undo and export, built from the entity's public properties
/// (column names are the snake_case property names; <c>Version</c> is left out). It follows the same rules as
/// <see cref="RowJson"/>: ids are strings, timestamps are cut to microseconds, decimals go through double.
/// </summary>
public static class RowMapper<T> where T : class, IRow, new()
{
    public static IReadOnlyList<RowColumn> Columns { get; } = Describe();

    public static JsonObject ToJson(T row)
    {
        var json = new JsonObject();
        foreach (var column in Columns) json[column.Name] = Write(column.Property.GetValue(row), column.Kind);
        return json;
    }

    public static void Apply(JsonNode node, T row, bool includeIdentity)
    {
        foreach (var column in Columns)
        {
            if (!includeIdentity && (column.Name == "id" || column.Name == "created_at")) continue;
            column.Property.SetValue(row, Read(node[column.Name], column.Kind));
        }
    }

    public static T FromJson(JsonNode node)
    {
        var row = new T();
        Apply(node, row, includeIdentity: true);
        return row;
    }

    private static RowColumn[] Describe()
    {
        var nullability = new NullabilityInfoContext();
        return typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p is { CanRead: true, CanWrite: true } && p.Name != "Version")
            .Select(p =>
            {
                var underlying = Nullable.GetUnderlyingType(p.PropertyType);
                var nullable = underlying is not null ||
                    (!p.PropertyType.IsValueType && nullability.Create(p).WriteState == NullabilityState.Nullable);
                return new RowColumn(Snake(p.Name), p, underlying ?? p.PropertyType, nullable);
            })
            .ToArray();
    }

    internal static string Snake(string name)
    {
        var chars = new List<char>();
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]))) chars.Add('_');
            chars.Add(char.ToLowerInvariant(name[i]));
        }
        return new string(chars.ToArray());
    }

    private static JsonNode? Write(object? value, Type kind) => value switch
    {
        null => null,
        Guid g => g.ToString(),
        string s => s,
        int i => i,
        decimal d => (double)d,
        bool b => b,
        DateOnly d => RowJson.Day(d),
        DateTimeOffset t => RowJson.Stamp(t),
        _ => throw new NotSupportedException($"Cannot snapshot a {kind.Name}."),
    };

    private static object? Read(JsonNode? node, Type kind)
    {
        if (node is null) return null;
        if (kind == typeof(Guid)) return Guid.Parse(node.GetValue<string>());
        if (kind == typeof(string)) return node.GetValue<string>();
        if (kind == typeof(int)) return node.GetValue<int>();
        if (kind == typeof(decimal)) return RowJson.Round(node.GetValue<double>());
        if (kind == typeof(bool)) return node.GetValue<bool>();
        if (kind == typeof(DateOnly)) return RowJson.ParseDate(node.GetValue<string>());
        if (kind == typeof(DateTimeOffset)) return RowJson.ParseStamp(node.GetValue<string>());
        throw new NotSupportedException($"Cannot read a {kind.Name}.");
    }
}

/// <summary>How one kind of row is described to the generic undo handler.</summary>
/// <param name="EntityType">The audit entity type, for example <c>keg</c>.</param>
/// <param name="Label">How the row is named in an undo conflict message.</param>
/// <param name="Marker">The column that flips between retire and restore (<c>retired_at</c>), or null.</param>
/// <param name="Guard">Extra reasons an undo must be refused (dependants, name clashes). Returns null when fine.</param>
public sealed record RowUndoSpec<T>(
    string EntityType,
    Func<T, string> Label,
    string? Marker = null,
    Func<BrewTrackDb, AuditRecord, Task<string?>>? Guard = null)
    where T : class, IRow, new();

/// <summary>
/// Reverses audit rows for a table that has no handler of its own. A row can be reversed only if it is still exactly
/// as the command left it. Undoing a create removes the row (the guard checks that nothing depends on it) and undoing
/// a removal puts it back. Each row is saved as it is applied, so a command that ended one row and added another
/// (an assignment) unwinds in order and the partial unique indexes never see both at once.
/// </summary>
public sealed class RowUndoHandler<T>(BrewTrackDb db, RowUndoSpec<T> spec) : IEntityUndoHandler
    where T : class, IRow, new()
{
    public string EntityType => spec.EntityType;

    public async Task<string?> CheckAsync(AuditRecord original, CancellationToken cancellationToken)
    {
        var current = await db.Set<T>().FindAsync([original.EntityId], cancellationToken);
        if (original.After is null)
        {
            if (current is not null) return $"This {Noun} exists again.";
        }
        else
        {
            if (current is null) return $"This {Noun} no longer exists.";
            if (!RowJson.SameContent(RowMapper<T>.ToJson(current), original.After))
                return $"{spec.Label(current)} has been changed since.";
        }
        return spec.Guard is null ? null : await spec.Guard(db, original);
    }

    public async Task ApplyAsync(AuditRecord original, CommandScope scope, CancellationToken cancellationToken)
    {
        if (original.After is null)
        {
            var restored = RowMapper<T>.FromJson(original.Before!);
            if (restored is IStamped stamped) stamped.UpdatedAt = RowJson.Micro(scope.At);
            db.Set<T>().Add(restored);
            scope.Record(spec.EntityType, restored.Id, AuditActions.Create, null, RowMapper<T>.ToJson(restored));
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        var row = await db.Set<T>().FindAsync([original.EntityId], cancellationToken)
            ?? throw AppException.NotFound($"This {Noun} no longer exists.");
        var snapshotBefore = RowMapper<T>.ToJson(row);
        if (original.Before is null)
        {
            db.Set<T>().Remove(row);
            scope.Record(spec.EntityType, row.Id, AuditActions.Delete, snapshotBefore, null);
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        RowMapper<T>.Apply(original.Before, row, includeIdentity: false);
        if (row is IStamped s) s.UpdatedAt = RowJson.Micro(scope.At);
        var after = RowMapper<T>.ToJson(row);
        var action = spec.Marker is null
            ? AuditActions.Update
            : RowJson.ActionFor(snapshotBefore, after, spec.Marker, AuditActions.Retire, AuditActions.Restore);
        scope.Record(spec.EntityType, row.Id, action, snapshotBefore, after);
        await db.SaveChangesAsync(cancellationToken);
    }

    private string Noun => spec.EntityType.Replace('_', ' ');
}

/// <summary>
/// Export, validation and import for a table that uses <see cref="RowMapper{T}"/>. Validation checks every column's
/// type, that required columns are present and that week columns are Mondays. <paramref name="checkRow"/> adds the
/// table's own rules, and <paramref name="checkSet"/> rules across rows (for example names unique among active rows).
/// </summary>
public sealed class RowExportTable<T>(
    string name,
    Func<IQueryable<T>, IOrderedQueryable<T>> order,
    Action<JsonObject, string, List<string>>? checkRow = null,
    Action<JsonArray, List<string>>? checkSet = null) : IExportTable
    where T : class, IRow, new()
{
    public string Name => name;

    public async Task<JsonArray> ExportAsync(BrewTrackDb db, CancellationToken cancellationToken)
    {
        var rows = await order(db.Set<T>().AsNoTracking()).ToListAsync(cancellationToken);
        return new JsonArray(rows.Select(r => (JsonNode)RowMapper<T>.ToJson(r)).ToArray());
    }

    public IReadOnlyList<string> Validate(JsonArray rows)
    {
        var problems = new List<string>();
        var ids = new HashSet<string>();
        for (var i = 0; i < rows.Count; i++)
        {
            var label = $"{name}[{i}]";
            if (rows[i] is not JsonObject row) { problems.Add($"{label} is not an object."); continue; }
            var before = problems.Count;
            foreach (var column in RowMapper<T>.Columns) CheckColumn(row, column, label, problems);
            if (ExportChecks.Guid(row["id"], out var id) && !ids.Add(id)) problems.Add($"{label}.id {id} is repeated.");
            if (problems.Count == before) checkRow?.Invoke(row, label, problems);
        }
        if (problems.Count == 0) checkSet?.Invoke(rows, problems);
        return problems;
    }

    public Task ClearAsync(BrewTrackDb db, CancellationToken cancellationToken) => db.Set<T>().ExecuteDeleteAsync(cancellationToken);

    public async Task InsertAsync(BrewTrackDb db, JsonArray rows, CancellationToken cancellationToken)
    {
        foreach (var node in rows) db.Set<T>().Add(RowMapper<T>.FromJson(node!));
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<int> CountAsync(BrewTrackDb db, CancellationToken cancellationToken) => db.Set<T>().CountAsync(cancellationToken);

    private static void CheckColumn(JsonObject row, RowColumn column, string label, List<string> problems)
    {
        var node = row[column.Name];
        var field = $"{label}.{column.Name}";
        if (node is null)
        {
            if (!column.Nullable) problems.Add($"{field} is required.");
            return;
        }

        var kind = column.Kind;
        if (kind == typeof(Guid)) { if (!ExportChecks.Guid(node, out _)) problems.Add($"{field} must be a uuid."); }
        else if (kind == typeof(string))
        {
            if (node is not JsonValue v || !v.TryGetValue<string>(out var s)) problems.Add($"{field} must be text.");
            else if (!column.Nullable && string.IsNullOrWhiteSpace(s)) problems.Add($"{field} is required.");
        }
        else if (kind == typeof(int)) { if (!ExportChecks.Integer(node, out _)) problems.Add($"{field} must be a whole number."); }
        else if (kind == typeof(decimal)) { if (!ExportChecks.Number(node, out _)) problems.Add($"{field} must be a number."); }
        else if (kind == typeof(bool)) { if (!ExportChecks.Bool(node)) problems.Add($"{field} must be true or false."); }
        else if (kind == typeof(DateOnly))
        {
            if (node is JsonValue v && v.TryGetValue<string>(out var text) &&
                DateOnly.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var date))
            {
                if (column.IsMondayDate && !IsoWeek.IsMonday(date)) problems.Add($"{field} {text} is not a Monday.");
            }
            else problems.Add($"{field} must be a date like 2026-11-23.");
        }
        else if (kind == typeof(DateTimeOffset)) { if (!ExportChecks.Stamp(node, required: true)) problems.Add($"{field} must be an ISO 8601 timestamp."); }
    }
}

/// <summary>Small helpers the row-based modules share.</summary>
public static class RowRules
{
    /// <summary>Names that are used by more than one active row (case-insensitive), for the export validators.</summary>
    public static void CheckActiveNamesUnique(JsonArray rows, string table, List<string> problems, string? scopeColumn = null)
    {
        var seen = new HashSet<string>();
        foreach (var node in rows)
        {
            if (node is not JsonObject row || row["retired_at"] is not null) continue;
            var name = row["name"]?.GetValue<string>();
            if (name is null) continue;
            var scope = scopeColumn is null ? "" : row[scopeColumn]?.ToString() ?? "";
            if (!seen.Add($"{scope}|{name.ToLowerInvariant()}")) problems.Add($"{table}.name \"{name}\" is used by another active row.");
        }
    }

    public static bool IsInteger(JsonNode? node) => ExportChecks.Integer(node, out _);

    public static JsonElement ToElement(JsonNode node) => JsonSerializer.SerializeToElement(node);
}
