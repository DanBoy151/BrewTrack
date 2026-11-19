using System.Text.Json;
using BrewTrack.Api.Ingredients;
using BrewTrack.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Integrations.Brewfather;

/// <summary>Everything one sync fetched, held in memory so nothing is written unless the whole fetch worked.</summary>
public sealed record FetchedData(
    IReadOnlyList<JsonElement> Batches,
    IReadOnlyList<JsonElement> Recipes,
    IReadOnlyDictionary<string, IReadOnlyList<JsonElement>> Inventory,
    IReadOnlyDictionary<string, JsonElement> Readings);

public sealed record CacheChanges(int BatchesAdded, int BatchesUpdated, int BatchesRemoved, int RecipesChanged, int InventoryChanged, int DriftFlagged);

/// <summary>
/// Writes a sync into the cache (Implementation Plan, stage 3). A batch or recipe whose revision and timestamp are the same as the cached
/// one is not touched, so an unchanged sync writes nothing. Brewfather's content hash is the fallback when a revision is missing.
/// The whole sync is saved in one go, so a failure leaves the old cache as it was.
/// </summary>
public static class BrewfatherCache
{
    public static async Task<CacheChanges> ApplyAsync(BrewTrackDb db, FetchedData data, string? zoneId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var overrides = await db.Overrides.ToListAsync(cancellationToken);
        var drift = 0;

        // ---- Batches ---------------------------------------------------------------------------------------------
        var existing = await db.BfBatches.ToDictionaryAsync(x => x.Id, cancellationToken);
        var seen = new HashSet<string>();
        var usage = (await db.IngredientUsage.ToListAsync(cancellationToken)).ToLookup(u => u.BatchId);
        int added = 0, updated = 0;
        foreach (var raw in data.Batches)
        {
            var n = BrewfatherNormaliser.Batch(raw, zoneId);
            var hash = BrewfatherNormaliser.ContentHash(raw);
            seen.Add(n.Id);
            if (existing.TryGetValue(n.Id, out var row))
            {
                var same = n.Rev.Length > 0 ? row.Rev == n.Rev && row.TimestampMs == n.TimestampMs : row.ContentHash == hash;
                if (same && row.BrewDate == n.BrewDate) continue;   // the date also depends on the time zone setting
                Copy(row, n, hash, now);
                updated++;
            }
            else
            {
                row = new BfBatchRow { Id = n.Id };
                Copy(row, n, hash, now);
                db.BfBatches.Add(row);
                added++;
            }
            await UpsertRawAsync(db, OverrideTargets.Batch, n.Id, raw, now, cancellationToken);
            IngredientDerivation.Replace(db, n.Id, raw, usage[n.Id], now);   // the ingredient dashboard reads these (stage 5)
            drift += Drift(overrides, OverrideTargets.Batch, n.Id, f => OverlayRules.BatchValue(row, f), now);
        }
        var gone = existing.Values.Where(b => !seen.Contains(b.Id)).ToList();
        foreach (var batch in gone)
        {
            db.BfBatches.Remove(batch);
            db.IngredientUsage.RemoveRange(usage[batch.Id]);
            await RemoveRawAsync(db, OverrideTargets.Batch, batch.Id, cancellationToken);
            var readings = await db.BfReadings.FindAsync([batch.Id], cancellationToken);
            if (readings is not null) db.BfReadings.Remove(readings);
        }

        // ---- Recipes ---------------------------------------------------------------------------------------------
        var existingRecipes = await db.BfRecipes.ToDictionaryAsync(x => x.Id, cancellationToken);
        var seenRecipes = new HashSet<string>();
        var recipesChanged = 0;
        foreach (var raw in data.Recipes)
        {
            var n = BrewfatherNormaliser.Recipe(raw);
            var hash = BrewfatherNormaliser.ContentHash(raw);
            seenRecipes.Add(n.Id);
            if (existingRecipes.TryGetValue(n.Id, out var row))
            {
                var same = n.Rev.Length > 0 ? row.Rev == n.Rev && row.TimestampMs == n.TimestampMs : row.ContentHash == hash;
                if (same) continue;
                Copy(row, n, hash, now);
            }
            else
            {
                row = new BfRecipeRow { Id = n.Id };
                Copy(row, n, hash, now);
                db.BfRecipes.Add(row);
            }
            recipesChanged++;
            await UpsertRawAsync(db, OverrideTargets.Recipe, n.Id, raw, now, cancellationToken);
            drift += Drift(overrides, OverrideTargets.Recipe, n.Id, f => OverlayRules.RecipeValue(row, f), now);
        }
        foreach (var recipe in existingRecipes.Values.Where(r => !seenRecipes.Contains(r.Id)))
        {
            db.BfRecipes.Remove(recipe);
            await RemoveRawAsync(db, OverrideTargets.Recipe, recipe.Id, cancellationToken);
            recipesChanged++;
        }

        // ---- Inventory -------------------------------------------------------------------------------------------
        var inventoryChanged = 0;
        var existingInventory = await db.BfInventory.ToListAsync(cancellationToken);
        foreach (var (type, items) in data.Inventory)
        {
            var byId = existingInventory.Where(x => x.Type == type).ToDictionary(x => x.Id);
            var ids = new HashSet<string>();
            foreach (var raw in items)
            {
                var n = BrewfatherNormaliser.InventoryItem(type, raw);
                ids.Add(n.Id);
                var text = raw.GetRawText();
                if (byId.TryGetValue(n.Id, out var row))
                {
                    if (row.Raw == text) continue;
                }
                else
                {
                    row = new BfInventoryItemRow { Type = type, Id = n.Id };
                    db.BfInventory.Add(row);
                }
                (row.Name, row.Amount, row.Unit, row.Raw, row.SyncedAt) = (n.Name, n.Amount, n.Unit, text, now);
                inventoryChanged++;
            }
            foreach (var stale in byId.Values.Where(x => !ids.Contains(x.Id)))
            {
                db.BfInventory.Remove(stale);
                inventoryChanged++;
            }
        }

        // ---- Readings --------------------------------------------------------------------------------------------
        foreach (var (batchId, readings) in data.Readings)
        {
            var row = await db.BfReadings.FindAsync([batchId], cancellationToken);
            if (row is null) db.BfReadings.Add(new BfReadingRow { BatchId = batchId, Readings = readings.GetRawText(), FetchedAt = now });
            else (row.Readings, row.FetchedAt) = (readings.GetRawText(), now);
        }

        await db.SaveChangesAsync(cancellationToken);
        return new CacheChanges(added, updated, gone.Count, recipesChanged, inventoryChanged, drift);
    }

    private static int Drift(List<OverrideRow> overrides, string entityType, string id, Func<string, string?> upstream, DateTimeOffset now) =>
        overrides.Where(o => o.EntityType == entityType && o.EntityId == id).Count(o => OverlayRules.DetectDrift(o, upstream(o.Field), now));

    private static void Copy(BfBatchRow row, NormalisedBatch n, string hash, DateTimeOffset now)
    {
        row.BatchNo = n.BatchNo;
        row.Name = n.Name;
        row.Status = n.Status;
        row.Hidden = n.Hidden;
        row.Archived = n.Archived;
        row.BrewDate = n.BrewDate;
        row.BottlingAt = n.BottlingAt;
        row.RecipeId = n.RecipeId;
        (row.StyleName, row.StyleCategory, row.StyleCategoryNumber, row.StyleLetter, row.StyleGuide) =
            (n.Style.Name, n.Style.Category, n.Style.CategoryNumber, n.Style.Letter, n.Style.Guide);
        (row.BatchSizeL, row.EstimatedOg, row.EstimatedFg, row.EstimatedIbu, row.EstimatedColour, row.MeasuredOg, row.MeasuredAbv) =
            (n.BatchSizeL, n.EstimatedOg, n.EstimatedFg, n.EstimatedIbu, n.EstimatedColour, n.MeasuredOg, n.MeasuredAbv);
        (row.Rev, row.TimestampMs, row.ContentHash) = (n.Rev, n.TimestampMs, hash);
        row.Ingredients = JsonSerializer.Serialize(n.Ingredients, Json);
        row.SyncedAt = now;
    }

    private static void Copy(BfRecipeRow row, NormalisedRecipe n, string hash, DateTimeOffset now)
    {
        row.Name = n.Name;
        (row.StyleName, row.StyleCategory, row.StyleCategoryNumber, row.StyleLetter, row.StyleGuide) =
            (n.Style.Name, n.Style.Category, n.Style.CategoryNumber, n.Style.Letter, n.Style.Guide);
        (row.BatchSizeL, row.Og, row.Fg, row.Abv, row.Ibu, row.Colour) = (n.BatchSizeL, n.Og, n.Fg, n.Abv, n.Ibu, n.Colour);
        (row.Rev, row.TimestampMs, row.ContentHash) = (n.Rev, n.TimestampMs, hash);
        row.Ingredients = JsonSerializer.Serialize(n.Ingredients, Json);
        row.SyncedAt = now;
    }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static async Task UpsertRawAsync(BrewTrackDb db, string type, string id, JsonElement raw, DateTimeOffset now, CancellationToken ct)
    {
        var row = await db.BfRawSnapshots.FindAsync([type, id], ct);
        if (row is null) db.BfRawSnapshots.Add(new BfRawSnapshotRow { EntityType = type, EntityId = id, Raw = raw.GetRawText(), UpdatedAt = now });
        else (row.Raw, row.UpdatedAt) = (raw.GetRawText(), now);
    }

    private static async Task RemoveRawAsync(BrewTrackDb db, string type, string id, CancellationToken ct)
    {
        var row = await db.BfRawSnapshots.FindAsync([type, id], ct);
        if (row is not null) db.BfRawSnapshots.Remove(row);
    }
}
