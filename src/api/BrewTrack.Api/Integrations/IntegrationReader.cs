using System.Globalization;
using System.Text.Json;
using BrewTrack.Api.Common;
using BrewTrack.Api.Integrations.Brewfather;
using BrewTrack.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Integrations;

/// <summary>
/// Reads the Brewfather copy (API Outline, section 11). Every field reads as override first, then upstream (V4 and V24), and the
/// upstream value comes alongside so the screen can show both. These read the cache, so they work when Brewfather is down.
/// </summary>
public sealed class IntegrationReader(BrewTrackDb db)
{
    /// <param name="limit">With <paramref name="offset"/>, one page of the newest-first list; both left out gives every batch.</param>
    public async Task<IReadOnlyList<BatchDto>> ListBatchesAsync(
        string? status, string? query, bool? linked, bool includeHidden, int? limit = null, int? offset = null, CancellationToken ct = default)
    {
        var q = db.BfBatches.AsNoTracking().AsQueryable();
        if (!includeHidden) q = q.Where(x => !x.Hidden && !x.Archived);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.BatchNo).ToListAsync(ct);
        var dtos = await ToDtosAsync(rows, ct);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var needle = query.Trim();
            dtos = dtos.Where(b => b.Name.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || (b.StyleName?.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false)
                || b.BatchNo?.ToString(CultureInfo.InvariantCulture) == needle.TrimStart('#')).ToList();
        }
        if (linked is { } wanted) dtos = dtos.Where(b => (b.BrewId is not null) == wanted).ToList();
        if (offset is > 0) dtos = dtos.Skip(offset.Value).ToList();
        if (limit is >= 0) dtos = dtos.Take(limit.Value).ToList();
        return dtos;
    }

    /// <summary>The batches that are fermenting (hidden and archived ones left out), newest first, each with its latest reading.</summary>
    public async Task<IReadOnlyList<CurrentBatchDto>> ListCurrentAsync(CancellationToken ct)
    {
        var rows = await db.BfBatches.AsNoTracking()
            .Where(x => !x.Hidden && !x.Archived && x.Status == Fermenting).OrderByDescending(x => x.BatchNo).ToListAsync(ct);
        var dtos = await ToDtosAsync(rows, ct);
        var ids = rows.Select(r => r.Id).ToList();
        var readings = (await db.BfReadings.AsNoTracking().Where(x => ids.Contains(x.BatchId)).ToListAsync(ct)).ToDictionary(x => x.BatchId, ParseReadings);
        return dtos.Select(b =>
        {
            readings.TryGetValue(b.Id, out var r);
            return new CurrentBatchDto(b, r?.Rows.LastOrDefault(), r?.Rows.Count ?? 0, r?.FetchedAt);
        }).ToList();
    }

    public const string Fermenting = "Fermenting";

    public async Task<BatchDetailDto> GetBatchAsync(string id, CancellationToken ct)
    {
        var row = await db.BfBatches.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("That batch is not in the Brewfather copy.");
        var dto = (await ToDtosAsync([row], ct))[0];
        var ingredients = JsonSerializer.Deserialize<List<IngredientLine>>(row.Ingredients, BrewfatherCache.Json) ?? [];
        var readingRow = await db.BfReadings.AsNoTracking().FirstOrDefaultAsync(x => x.BatchId == id, ct);
        return new BatchDetailDto(dto, ingredients, readingRow is null ? null : ParseReadings(readingRow));
    }

    public async Task<IReadOnlyList<RecipeDto>> ListRecipesAsync(string? query, CancellationToken ct)
    {
        var rows = await db.BfRecipes.AsNoTracking().OrderBy(x => x.Name).ToListAsync(ct);
        var dtos = await ToDtosAsync(rows, ct);
        if (string.IsNullOrWhiteSpace(query)) return dtos;
        var needle = query.Trim();
        return dtos.Where(r => r.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) || (r.StyleName?.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
    }

    public async Task<RecipeDetailDto> GetRecipeAsync(string id, CancellationToken ct)
    {
        var row = await db.BfRecipes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("That recipe is not in the Brewfather copy.");
        var dto = (await ToDtosAsync([row], ct))[0];
        return new RecipeDetailDto(dto, JsonSerializer.Deserialize<List<IngredientLine>>(row.Ingredients, BrewfatherCache.Json) ?? []);
    }

    public async Task<IReadOnlyList<InventoryItemDto>> ListInventoryAsync(string? type, CancellationToken ct)
    {
        var q = db.BfInventory.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(type)) q = q.Where(x => x.Type == type);
        return (await q.OrderBy(x => x.Type).ThenBy(x => x.Name).ToListAsync(ct)).Select(x => new InventoryItemDto(x.Type, x.Id, x.Name, x.Amount, x.Unit)).ToList();
    }

    public async Task<IReadOnlyList<OverrideDto>> ListOverridesAsync(string? entityType, string? entityId, bool? drifted, CancellationToken ct)
    {
        var q = db.Overrides.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(entityType)) q = q.Where(x => x.EntityType == entityType);
        if (!string.IsNullOrWhiteSpace(entityId)) q = q.Where(x => x.EntityId == entityId);
        if (drifted == true) q = q.Where(x => x.DriftValue != null);
        return (await q.OrderBy(x => x.CreatedAt).ToListAsync(ct)).Select(OverrideDto.From).ToList();
    }

    // ---- Building the dtos ------------------------------------------------------------------------------------------

    private async Task<List<BatchDto>> ToDtosAsync(List<BfBatchRow> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var overrides = await db.Overrides.AsNoTracking().Where(o => o.EntityType == OverrideTargets.Batch && ids.Contains(o.EntityId)).ToListAsync(ct);
        var brews = await db.Brews.AsNoTracking().Where(b => b.DeletedAt == null && b.BfBatchId != null && ids.Contains(b.BfBatchId)).ToListAsync(ct);
        return rows.Select(r =>
        {
            var mine = overrides.Where(o => o.EntityId == r.Id).ToList();
            string? Effective(string field) => OverlayRules.Effective(OverlayRules.BatchValue(r, field), mine.FirstOrDefault(o => o.Field == field));
            var brew = brews.FirstOrDefault(b => b.BfBatchId == r.Id);
            var date = Effective("brewDate");
            return new BatchDto(
                r.Id, r.BatchNo, Effective("name") ?? r.Name, r.Status, r.Hidden, r.Archived,
                date is null ? null : DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture), Effective("styleName"),
                r.StyleCategory, r.StyleCategoryNumber, r.StyleLetter, r.StyleGuide, r.RecipeId, r.BatchSizeL,
                r.EstimatedOg, r.EstimatedFg, r.EstimatedIbu, r.EstimatedColour, r.MeasuredOg, r.MeasuredAbv,
                brew?.Id, brew?.Name, new UpstreamBatch(r.Name, r.BrewDate, r.StyleName),
                mine.Select(OverrideDto.From).ToList(), mine.Any(o => o.DriftValue is not null), r.SyncedAt);
        }).ToList();
    }

    private async Task<List<RecipeDto>> ToDtosAsync(List<BfRecipeRow> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var overrides = await db.Overrides.AsNoTracking().Where(o => o.EntityType == OverrideTargets.Recipe && ids.Contains(o.EntityId)).ToListAsync(ct);
        return rows.Select(r =>
        {
            var mine = overrides.Where(o => o.EntityId == r.Id).ToList();
            string? Effective(string field) => OverlayRules.Effective(OverlayRules.RecipeValue(r, field), mine.FirstOrDefault(o => o.Field == field));
            return new RecipeDto(
                r.Id, Effective("name") ?? r.Name, Effective("styleName"), r.StyleCategory, r.StyleCategoryNumber, r.StyleLetter, r.StyleGuide,
                r.BatchSizeL, r.Og, r.Fg, r.Abv, r.Ibu, r.Colour, new UpstreamRecipe(r.Name, r.StyleName),
                mine.Select(OverrideDto.From).ToList(), mine.Any(o => o.DriftValue is not null), r.SyncedAt);
        }).ToList();
    }

    /// <summary>Readings are manual or device rows with a time in milliseconds. Unknown shapes are skipped, never fatal.</summary>
    private static ReadingsDto ParseReadings(BfReadingRow row)
    {
        var rows = new List<ReadingDto>();
        using var doc = JsonDocument.Parse(row.Readings);
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in doc.RootElement.EnumerateArray())
            {
                if (BrewfatherNormaliser.Long(r, "time") is not { } ms) continue;
                rows.Add(new ReadingDto(DateTimeOffset.FromUnixTimeMilliseconds(ms), BrewfatherNormaliser.Number(r, "sg"),
                    BrewfatherNormaliser.Number(r, "temp"), BrewfatherNormaliser.Text(r, "comment"), BrewfatherNormaliser.Text(r, "type")));
            }
        }
        return new ReadingsDto(row.FetchedAt, rows.OrderBy(r => r.At).ToList());
    }
}
