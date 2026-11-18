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
