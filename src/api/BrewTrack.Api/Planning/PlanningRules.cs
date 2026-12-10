using System.Text.Json;
using BrewTrack.Api.Ingredients;
using BrewTrack.Api.Integrations.Brewfather;

namespace BrewTrack.Api.Planning;

/// <summary>
/// One ingredient a brew calls for. <c>Amount</c> and <c>Deducted</c> are canonical (grams, millilitres or the line's own unit);
/// <c>Deducted</c> is what Brewfather has already taken from inventory for this batch, so it is not needed from stock again.
/// </summary>
public sealed record DemandLine(string Category, string Name, string? InventoryId, double Amount, double Deducted, string Unit);

/// <summary>One item of Brewfather inventory, with its amount in the canonical unit.</summary>
public sealed record StockItem(string Category, string Id, string Name, double Amount, string Unit);

/// <summary>A selected brew and what it calls for. An unscheduled brew has no week.</summary>
public sealed record PlannedBrew(Guid Id, string Name, DateOnly? StartWeek, IReadOnlyList<DemandLine> Lines);

public static class PlanStatus
{
    /// <summary>Enough is held.</summary>
    public const string Ok = "ok";

    /// <summary>More is required than is held.</summary>
    public const string Short = "short";

    /// <summary>No inventory item goes by this name, so what is held is unknown.</summary>
    public const string Unmatched = "unmatched";

    /// <summary>Stock is held, but in a unit that cannot be compared with the one required.</summary>
    public const string UnitsDiffer = "units_differ";
}

/// <summary>What one brew adds to a row.</summary>
public sealed record PlanUse(Guid BrewId, string BrewName, DateOnly? StartWeek, double Amount, double Deducted);

/// <summary>One ingredient in one unit, across the selected brews.</summary>
public sealed record PlanRow(
    string Category, string Name, Guid? GroupId, string Unit, double Required, double? Held, double? Difference, string Status,
    IReadOnlyList<Total> OtherHeld, DateOnly? ShortFromWeek, DateOnly? OrderBy, IReadOnlyList<PlanUse> Uses);

/// <summary>
/// The rules of the order planner: what a batch or recipe calls for, how it is matched to inventory (by Brewfather's item id, then by
/// the normalised name and the user's ingredient groups), and in which week the running total first passes what is held. Pure.
/// </summary>
public static class PlanningRules
{
    private static readonly (string Kind, string Plural)[] Kinds =
        [("fermentable", "fermentables"), ("hop", "hops"), ("misc", "miscs"), ("yeast", "yeasts")];

    /// <summary>The category for an inventory type, such as <c>hops</c>.</summary>
    public static string? CategoryOfInventory(string type) => IngredientCategories.FromKind(type.TrimEnd('s'));

    // ---- What a batch or recipe calls for -------------------------------------------------------------------------

    /// <summary>The batch's own lines, which can differ from its recipe. A batch that has none falls back to its embedded recipe.</summary>
    public static IReadOnlyList<DemandLine> FromBatch(JsonElement batch)
    {
        var lines = Read(batch, plural => [$"batch{Capitalise(plural)}", $"batch{Capitalise(plural)}Local"]);
        return lines.Count > 0 ? lines : FromRecipe(BrewfatherNormaliser.Child(batch, "recipe"));
    }

    public static IReadOnlyList<DemandLine> FromRecipe(JsonElement recipe) => Read(recipe, plural => [plural]);

    private static List<DemandLine> Read(JsonElement source, Func<string, string[]> arrays)
    {
        var lines = new List<DemandLine>();
        foreach (var (kind, plural) in Kinds)
        {
            var category = IngredientCategories.FromKind(kind)!;
            foreach (var item in arrays(plural).SelectMany(key => BrewfatherNormaliser.Items(source, key)))
            {
                var amount = BrewfatherNormaliser.Number(item, "amount") ?? 0;
                if (amount <= 0) continue;
                var unit = BrewfatherNormaliser.ImpliedUnit(kind) ?? BrewfatherNormaliser.Text(item, "unit") ?? (kind == "yeast" ? "pkg" : null);
                var (needed, canonicalUnit) = IngredientRules.Canonical(amount, unit);
                var (removed, removedUnit) = IngredientRules.Canonical(
                    BrewfatherNormaliser.Number(item, "removedAmount") ?? 0, BrewfatherNormaliser.Text(item, "removedUnit") ?? unit);
                var deducted = removedUnit == canonicalUnit ? Math.Clamp(removed, 0, needed) : 0;
                var name = (BrewfatherNormaliser.Text(item, "name") ?? "Unnamed").Trim();
                lines.Add(new DemandLine(category, name, BrewfatherNormaliser.Text(item, "_id"), Round(needed - deducted), Round(deducted), canonicalUnit));
            }
        }
        return lines;
    }

    // ---- The comparison -------------------------------------------------------------------------------------------

    private sealed record Bucket(string Category, string Ref);

    private sealed record Demand(Bucket Bucket, string Unit, PlannedBrew Brew, DemandLine Line, Guid? GroupId, string? GroupName);

    /// <summary>
    /// One row per ingredient and unit. Brews are taken in week order (unscheduled ones last), so the week a row first runs short
    /// is the first week by which the stock must have been topped up. The order-by date is that week less the lead time. A row
    /// whose stock cannot be told (unmatched, or different units) is dated from the first week it is needed, as something to check.
    /// </summary>
    public static IReadOnlyList<PlanRow> Compare(
        IReadOnlyList<PlannedBrew> brews, IReadOnlyList<StockItem> stock, Func<string, string, GroupRef?> groupOf, int leadWeeks)
    {
        (Bucket Bucket, GroupRef? Group) Resolve(string category, string name)
        {
            var key = IngredientRules.NormaliseName(name);
            var group = groupOf(category, key);
            return (new Bucket(category, group is null ? IngredientRules.KeyRef(key) : IngredientRules.GroupRef(group.Id)), group);
        }

        var stockById = stock.GroupBy(s => (s.Category, s.Id)).ToDictionary(g => g.Key, g => g.First());
        var held = stock.GroupBy(s => Resolve(s.Category, s.Name).Bucket).ToDictionary(g => g.Key, g => g.ToList());

        var ordered = brews.OrderBy(b => b.StartWeek is null).ThenBy(b => b.StartWeek).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var demands = new List<Demand>();
        foreach (var brew in ordered)
        {
            foreach (var line in brew.Lines)
            {
                // The inventory item the line points at decides the name, so a renamed line still finds its stock.
                var name = line.InventoryId is { } id && stockById.TryGetValue((line.Category, id), out var item) ? item.Name : line.Name;
                var (bucket, group) = Resolve(line.Category, name);
                demands.Add(new Demand(bucket, line.Unit, brew, line, group?.Id, group?.Name));
            }
        }

        var rows = demands.GroupBy(d => (d.Bucket, d.Unit)).Select(g =>
        {
            var first = g.First();
            var required = Round(g.Sum(d => d.Line.Amount));
            var name = first.GroupName ?? g.GroupBy(d => d.Line.Name).OrderByDescending(x => x.Count()).ThenBy(x => x.Key, StringComparer.Ordinal).First().Key;
            var uses = g.GroupBy(d => d.Brew.Id)
                .Select(x => new PlanUse(x.Key, x.First().Brew.Name, x.First().Brew.StartWeek, Round(x.Sum(d => d.Line.Amount)), Round(x.Sum(d => d.Line.Deducted))))
                .ToList();

            var items = held.GetValueOrDefault(first.Bucket);
            var inUnit = items is null ? null : (double?)Round(items.Where(i => i.Unit == first.Unit).Sum(i => i.Amount));
            var other = (items ?? []).Where(i => i.Unit != first.Unit && i.Amount > 0)
                .GroupBy(i => i.Unit).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new Total(x.Key, Round(x.Sum(i => i.Amount)))).ToList();

            string status;
            if (items is null) status = required > 0 ? PlanStatus.Unmatched : PlanStatus.Ok;
            else if (inUnit == 0 && other.Count > 0 && required > 0) (status, inUnit) = (PlanStatus.UnitsDiffer, null);
            else status = required > inUnit ? PlanStatus.Short : PlanStatus.Ok;

            DateOnly? shortFrom = null;
            if (status == PlanStatus.Short)
            {
                var running = 0.0;
                shortFrom = uses.FirstOrDefault(u => (running = Round(running + u.Amount)) > inUnit)?.StartWeek;
            }
            var dueWeek = status is PlanStatus.Unmatched or PlanStatus.UnitsDiffer ? uses.FirstOrDefault(u => u.Amount > 0)?.StartWeek : shortFrom;

            return new PlanRow(
                first.Bucket.Category, name, first.GroupId, first.Unit, required, inUnit,
                inUnit is { } h ? Round(h - required) : null, status, other, shortFrom, dueWeek?.AddDays(-7 * leadWeeks), uses);
        });

        return rows
            .OrderBy(r => Array.IndexOf(IngredientCategories.All, r.Category))
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Unit, StringComparer.Ordinal)
            .ToList();
    }

    private static string Capitalise(string s) => char.ToUpperInvariant(s[0]) + s[1..];

    private static double Round(double v) => Math.Round(v, 4);
}
