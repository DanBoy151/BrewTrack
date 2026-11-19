using System.Text.Json;
using System.Text.Json.Nodes;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Platform.Settings;

/// <summary>Reads settings and seeds the defaults. Edits go through <see cref="PatchSettingsHandler"/>.</summary>
public sealed class SettingsService(BrewTrackDb db, SettingsCatalog catalog, IClock clock)
{
    public async Task<Dictionary<string, JsonElement>> GetAllAsync(CancellationToken cancellationToken)
    {
        var rows = await db.Settings.AsNoTracking().OrderBy(x => x.Key).ToListAsync(cancellationToken);
        return ToMap(rows);
    }

    /// <summary>One setting as a number, or the default when it is not there.</summary>
    public async Task<int> GetIntAsync(string key, CancellationToken cancellationToken)
    {
        var row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == key, cancellationToken);
        if (row is not null && JsonDocument.Parse(row.Value).RootElement is { ValueKind: JsonValueKind.Number } n && n.TryGetInt32(out var value)) return value;
        return catalog.Definitions.TryGetValue(key, out var def) && def.Default() is JsonValue d && d.TryGetValue<int>(out var fallback) ? fallback : 0;
    }

    /// <summary>Points per medal for Brewer of the Year, or 3, 2, 1 when the setting is missing.</summary>
    public async Task<Competitions.BotyPoints> GetBotyPointsAsync(CancellationToken cancellationToken)
    {
        var row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == "competition.boty_points", cancellationToken);
        if (row is null) return Competitions.BotyPoints.Default;
        var root = JsonDocument.Parse(row.Value).RootElement;
        int Read(string name, int fallback) => root.TryGetProperty(name, out var p) && p.TryGetInt32(out var n) ? n : fallback;
        return new Competitions.BotyPoints(Read("gold", 3), Read("silver", 2), Read("bronze", 1));
    }

    /// <summary>One setting as text, or null when it is not there.</summary>
    public async Task<string?> GetStringAsync(string key, CancellationToken cancellationToken)
    {
        var row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == key, cancellationToken);
        return row is null ? null : JsonSerializer.Deserialize<string>(row.Value);
    }

    public static Dictionary<string, JsonElement> ToMap(IEnumerable<SettingRow> rows) =>
        rows.OrderBy(r => r.Key, StringComparer.Ordinal)
            .ToDictionary(r => r.Key, r => JsonDocument.Parse(r.Value).RootElement.Clone());

    /// <summary>Inserts any setting that has no row yet. Existing values are never touched.</summary>
    public async Task EnsureDefaultsAsync(CancellationToken cancellationToken)
    {
        var existing = await db.Settings.Select(x => x.Key).ToListAsync(cancellationToken);
        var now = clock.UtcNow;
        foreach (var def in catalog.Definitions.Values.Where(d => !existing.Contains(d.Key)))
        {
            db.Settings.Add(new SettingRow { Key = def.Key, Value = def.Default().ToJsonString(), UpdatedAt = now });
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The audit snapshot of one setting: its key and value.</summary>
    public static JsonNode Snapshot(string key, string valueJson) =>
        new JsonObject { ["key"] = key, ["value"] = JsonNode.Parse(valueJson) };

    public static Guid EntityId(string key) => DeterministicGuid.From($"setting:{key}");
}
