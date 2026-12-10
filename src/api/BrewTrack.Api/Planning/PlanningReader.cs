using System.Text.Json;
using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Ingredients;
using BrewTrack.Api.Integrations;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Settings;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Planning;

/// <summary>Which ingredient list a brew is planned from.</summary>
public static class PlanSources
{
    public const string Batch = "batch";
    public const string Recipe = "recipe";
}

/// <summary>
/// A calendar brew that is still to be brewed. <c>Source</c> is null when it cannot be planned, and <c>Problem</c> says why.
/// </summary>
public sealed record PlanBrewDto(
    Guid Id, string Name, string Colour, DateOnly? StartWeek, string? Source, string? SourceName, string? Problem,
    decimal? VolumeL, double? SourceBatchSizeL, bool VolumeDiffers);

public sealed record PlanBrewsDto(IReadOnlyList<PlanBrewDto> Brews, DateOnly CurrentWeek, int OrderLeadWeeks);

/// <summary>An inventory item's name, so an unmatched ingredient can be matched to it.</summary>
public sealed record StockNameDto(string Category, string Name, Guid? GroupId);

public sealed record RequirementsDto(IReadOnlyList<PlanRow> Rows, IReadOnlyList<StockNameDto> Stock, DateOnly Today);

/// <summary>The order planner's read side. It reads the Brewfather copy, so it works while Brewfather is down.</summary>
public sealed class PlanningReader(BrewTrackDb db, BrewSupport support, SettingsService settings)
{
    public const int MaxBrews = 200;

    /// <summary>How far a brew's volume may be from the recipe's before the screen points it out.</summary>
    private const double VolumeToleranceL = 0.5;

    private sealed record Planned(PlanBrewDto Dto, string? EntityType, string? EntityId);

    public async Task<PlanBrewsDto> BrewsAsync(CancellationToken ct)
    {
        var week = await support.CurrentMondayAsync(ct);
        var planned = await PlannedAsync(week, ct);
        return new PlanBrewsDto(planned.Select(p => p.Dto).ToList(), week, await settings.GetIntAsync("planning.order_lead_weeks", ct));
    }

    public async Task<RequirementsDto> RequirementsAsync(IReadOnlyList<Guid> brewIds, CancellationToken ct)
    {
        if (brewIds.Count > MaxBrews)
            throw AppException.Validation(new Dictionary<string, string[]> { ["brewId"] = [$"Choose {MaxBrews} brews or fewer."] });

        var week = await support.CurrentMondayAsync(ct);
        // A brew that has since been brewed, deleted or unlinked is simply not counted.
        var wanted = brewIds.ToHashSet();
        var selected = (await PlannedAsync(week, ct)).Where(p => wanted.Contains(p.Dto.Id) && p.EntityId is not null).ToList();

        var ids = selected.Select(p => p.EntityId!).ToList();
        var snapshots = (await db.BfRawSnapshots.AsNoTracking().Where(x => ids.Contains(x.EntityId)).ToListAsync(ct))
            .ToDictionary(x => (x.EntityType, x.EntityId), x => x.Raw);

        var brews = selected.Select(p =>
        {
            IReadOnlyList<DemandLine> lines = [];
            if (snapshots.TryGetValue((p.EntityType!, p.EntityId!), out var raw))
            {
                using var doc = JsonDocument.Parse(raw);
                lines = p.Dto.Source == PlanSources.Batch ? PlanningRules.FromBatch(doc.RootElement) : PlanningRules.FromRecipe(doc.RootElement);
            }
            return new PlannedBrew(p.Dto.Id, p.Dto.Name, p.Dto.StartWeek, lines);
        }).ToList();

        var stock = (await db.BfInventory.AsNoTracking().ToListAsync(ct))
            .Select(i =>
            {
                var (amount, unit) = IngredientRules.Canonical(i.Amount ?? 0, i.Unit);
                return new StockItem(PlanningRules.CategoryOfInventory(i.Type) ?? "", i.Id, i.Name, amount, unit);
            })
            .Where(s => s.Category.Length > 0)
            .ToList();

        var groups = await db.IngredientGroups.AsNoTracking().ToDictionaryAsync(g => g.Id, ct);
        var aliases = (await db.IngredientAliases.AsNoTracking().ToListAsync(ct)).ToDictionary(a => (a.Category, a.Key));
        GroupRef? GroupOf(string category, string key) =>
            aliases.TryGetValue((category, key), out var a) && groups.TryGetValue(a.GroupId, out var g) ? new GroupRef(g.Id, g.Name) : null;

        var rows = PlanningRules.Compare(brews, stock, GroupOf, await settings.GetIntAsync("planning.order_lead_weeks", ct));
        var names = stock.Select(s => new StockNameDto(s.Category, s.Name, GroupOf(s.Category, IngredientRules.NormaliseName(s.Name))?.Id))
            .Distinct().OrderBy(s => s.Category).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return new RequirementsDto(rows, names, await support.TodayAsync(ct));
    }

    /// <summary>
    /// The brews still to be brewed, in week order with unscheduled ones last. A linked batch wins over a linked recipe. A batch that
    /// has reached Brewing has used its ingredients, so its brew is left out, as is a past brew with no planned batch.
    /// </summary>
    private async Task<List<Planned>> PlannedAsync(DateOnly currentWeek, CancellationToken ct)
    {
        var brews = await db.Brews.AsNoTracking().Where(b => b.DeletedAt == null).ToListAsync(ct);
        var batches = await db.BfBatches.AsNoTracking()
            .Select(b => new { b.Id, b.Name, b.Status, b.BatchNo, b.BatchSizeL }).ToDictionaryAsync(b => b.Id, ct);
        var recipes = await db.BfRecipes.AsNoTracking()
            .Select(r => new { r.Id, r.Name, r.BatchSizeL }).ToDictionaryAsync(r => r.Id, ct);

        var result = new List<Planned>();
        foreach (var brew in brews.OrderBy(b => b.StartWeek is null).ThenBy(b => b.StartWeek).ThenBy(b => b.CreatedAt))
        {
            var batch = brew.BfBatchId is { } b ? batches.GetValueOrDefault(b) : null;
            if (batch is not null && IngredientRules.IsCounted(batch.Status)) continue;
            if (batch is null && brew.StartWeek < currentWeek) continue;

            string? source = null, sourceName = null, problem = null, entityType = null, entityId = null;
            double? size = null;
            if (batch is not null)
            {
                (source, sourceName, size) = (PlanSources.Batch, $"#{batch.BatchNo} {batch.Name}", batch.BatchSizeL);
                (entityType, entityId) = (OverrideTargets.Batch, batch.Id);
            }
            else if (brew.BfRecipeId is { } r && recipes.GetValueOrDefault(r) is { } recipe)
            {
                (source, sourceName, size) = (PlanSources.Recipe, recipe.Name, recipe.BatchSizeL);
                (entityType, entityId) = (OverrideTargets.Recipe, recipe.Id);
            }
            else
            {
                problem = brew.BfRecipeId is not null || brew.BfBatchId is not null
                    ? "Its recipe is no longer in the Brewfather copy."
                    : "No recipe is linked.";
            }

            var differs = brew.VolumeL is { } v && size is { } s && Math.Abs((double)v - s) > VolumeToleranceL;
            result.Add(new Planned(
                new PlanBrewDto(brew.Id, brew.Name, brew.Colour, brew.StartWeek, source, sourceName, problem, brew.VolumeL, size, differs),
                entityType, entityId));
        }
        return result;
    }
}
