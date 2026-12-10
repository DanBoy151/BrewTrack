using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BrewTrack.Api.Integrations.Brewfather;

/// <summary>
/// One ingredient of a batch or recipe, merged per ingredient (spike decision D3). <c>Amount</c> is what the batch used:
/// the batch ingredient's own amount, summed over every line of that ingredient. <c>RemovedAmount</c> is what Brewfather
/// took from inventory (0 means it was not deducted), and <c>RecipeAmount</c> is what the embedded recipe asked for.
/// </summary>
public sealed record IngredientLine(
    string Kind, string Name, string? Unit, double Amount, double RemovedAmount, bool Deducted, double? RecipeAmount, bool Local, int Lines);

public sealed record StyleInfo(string? Name, string? Category, string? CategoryNumber, string? Letter, string? Guide);

public sealed record NormalisedBatch(
    string Id, int? BatchNo, string Name, string Status, bool Hidden, bool Archived, DateOnly? BrewDate, DateTimeOffset? BottlingAt,
    string? RecipeId, StyleInfo Style, double? BatchSizeL, double? EstimatedOg, double? EstimatedFg, double? EstimatedIbu,
    double? EstimatedColour, double? MeasuredOg, double? MeasuredAbv, string Rev, long TimestampMs, IReadOnlyList<IngredientLine> Ingredients);

public sealed record NormalisedRecipe(
    string Id, string Name, StyleInfo Style, double? BatchSizeL, double? Og, double? Fg, double? Abv, double? Ibu, double? Colour,
    string Rev, long TimestampMs, IReadOnlyList<IngredientLine> Ingredients);

public sealed record NormalisedInventoryItem(string Type, string Id, string Name, double? Amount, string? Unit);

/// <summary>
/// Turns Brewfather's JSON into what BrewTrack stores (Spike Findings, section 4). No database, no clock and no network,
/// so every rule is tested against the sanitised fixtures. Unknown fields are ignored and missing ones are tolerated.
/// </summary>
public static class BrewfatherNormaliser
{
    public static readonly string[] IngredientKinds = ["fermentable", "hop", "misc", "yeast"];

    /// <summary>The API leaves out the unit on fermentables (kilograms) and hops (grams). Yeasts and miscs carry their own.</summary>
    public static string? ImpliedUnit(string kind) => kind switch { "fermentable" => "kg", "hop" => "g", _ => null };

    public static NormalisedBatch Batch(JsonElement raw, string? zoneId)
    {
        var recipe = Child(raw, "recipe");
        var name = Text(recipe, "name") ?? Text(raw, "name") ?? $"Batch {Int(raw, "batchNo")}";
        return new NormalisedBatch(
            Id: Text(raw, "_id") ?? throw new FormatException("A batch has no _id."),
            BatchNo: Int(raw, "batchNo"),
            Name: name,
            Status: Text(raw, "status") ?? "Unknown",
            Hidden: Bool(raw, "hidden"),
            Archived: Bool(raw, "_archived"),
            BrewDate: LocalDate(Long(raw, "brewDate"), zoneId),
            BottlingAt: Long(raw, "bottlingDate") is { } b ? DateTimeOffset.FromUnixTimeMilliseconds(b) : null,
            RecipeId: Text(recipe, "_id"),
            Style: Style(recipe),
            BatchSizeL: Number(raw, "measuredBatchSize") ?? Number(recipe, "batchSize"),
            EstimatedOg: Number(raw, "estimatedOg"),
            EstimatedFg: Number(raw, "estimatedFg"),
            EstimatedIbu: Number(raw, "estimatedIbu"),
            EstimatedColour: Number(raw, "estimatedColor"),
            MeasuredOg: Number(raw, "measuredOg"),
            MeasuredAbv: Number(raw, "measuredAbv"),
            Rev: Text(raw, "_rev") ?? "",
            TimestampMs: Long(raw, "_timestamp_ms") ?? 0,
            Ingredients: BatchIngredients(raw, recipe));
    }

    public static NormalisedRecipe Recipe(JsonElement raw) => new(
        Id: Text(raw, "_id") ?? throw new FormatException("A recipe has no _id."),
        Name: Text(raw, "name") ?? "Unnamed recipe",
        Style: Style(raw),
        BatchSizeL: Number(raw, "batchSize"),
        Og: Number(raw, "og"),
        Fg: Number(raw, "fg"),
        Abv: Number(raw, "abv"),
        Ibu: Number(raw, "ibu"),
        Colour: Number(raw, "color"),
        Rev: Text(raw, "_rev") ?? "",
        TimestampMs: Long(raw, "_timestamp_ms") ?? 0,
        Ingredients: RecipeIngredients(raw));

    public static NormalisedInventoryItem InventoryItem(string type, JsonElement raw) => new(
        type, Text(raw, "_id") ?? throw new FormatException("An inventory item has no _id."), Text(raw, "name") ?? "Unnamed",
        Number(raw, "inventory"),   // not "amount", which is a default recipe quantity rather than stock
        type switch { "fermentables" => "kg", "hops" => "g", _ => Text(raw, "unit") ?? Text(raw, "inventoryUnit") ?? (type == "yeasts" ? "pkg" : null) });

    // ---- Ingredients --------------------------------------------------------------------------------------------

    /// <summary>
    /// The batch's own lines, merged per ingredient name within each kind, with the amounts Brewfather removed from inventory and
    /// the embedded recipe's amount alongside. Local lines (ingredients typed into the batch that are not in the user's
    /// inventory) are kept apart from matched lines of the same name.
    /// </summary>
    public static IReadOnlyList<IngredientLine> BatchIngredients(JsonElement batch, JsonElement recipe)
    {
        var lines = new List<IngredientLine>();
        foreach (var kind in IngredientKinds)
        {
            var recipeAmounts = SumByName(Items(recipe, Plural(kind)));
            foreach (var local in new[] { false, true })
            {
                var key = $"batch{Capitalise(Plural(kind))}{(local ? "Local" : "")}";
                var merged = new Dictionary<string, (string Name, string? Unit, double Amount, double Removed, int Lines)>();
                foreach (var item in Items(batch, key))
                {
                    var name = Text(item, "name") ?? "Unnamed";
                    var id = name.Trim().ToLowerInvariant();
                    var amount = Number(item, "amount") ?? 0;
                    var removed = Number(item, "removedAmount") ?? 0;
                    merged.TryGetValue(id, out var existing);
                    merged[id] = (existing.Name ?? name, existing.Unit ?? UnitOf(kind, item), existing.Amount + amount, existing.Removed + removed, existing.Lines + 1);
                }
                foreach (var (id, m) in merged)
                {
                    double? recipeAmount = !local && recipeAmounts.TryGetValue(id, out var r) ? r : null;
                    lines.Add(new IngredientLine(kind, m.Name, m.Unit, Round(m.Amount), Round(m.Removed), m.Removed > 0, recipeAmount is { } ra ? Round(ra) : null, local, m.Lines));
                }
            }
        }
        return lines;
    }

    public static IReadOnlyList<IngredientLine> RecipeIngredients(JsonElement recipe)
    {
        var lines = new List<IngredientLine>();
        foreach (var kind in IngredientKinds)
        {
            var merged = new Dictionary<string, (string Name, string? Unit, double Amount, int Lines)>();
            foreach (var item in Items(recipe, Plural(kind)))
            {
                var name = Text(item, "name") ?? "Unnamed";
                var id = name.Trim().ToLowerInvariant();
                merged.TryGetValue(id, out var existing);
                merged[id] = (existing.Name ?? name, existing.Unit ?? UnitOf(kind, item), existing.Amount + (Number(item, "amount") ?? 0), existing.Lines + 1);
            }
            lines.AddRange(merged.Values.Select(m => new IngredientLine(kind, m.Name, m.Unit, Round(m.Amount), 0, false, null, false, m.Lines)));
        }
        return lines;
    }

    private static string? UnitOf(string kind, JsonElement item) => ImpliedUnit(kind) ?? Text(item, "unit") ?? (kind == "yeast" ? "pkg" : null);

    private static Dictionary<string, double> SumByName(IEnumerable<JsonElement> items)
    {
        var totals = new Dictionary<string, double>();
        foreach (var item in items)
        {
            var id = (Text(item, "name") ?? "Unnamed").Trim().ToLowerInvariant();
            totals[id] = totals.GetValueOrDefault(id) + (Number(item, "amount") ?? 0);
        }
        return totals;
    }

    private static string Plural(string kind) => kind switch { "fermentable" => "fermentables", "hop" => "hops", "misc" => "miscs", _ => "yeasts" };

    private static string Capitalise(string s) => char.ToUpperInvariant(s[0]) + s[1..];

    private static double Round(double v) => Math.Round(v, 4);

    // ---- Dates ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// A Unix millisecond timestamp as a calendar date in the display time zone (decision D2). Brewfather stores a brew date as a
    /// moment, often local midnight expressed in UTC, so taking the UTC date would be a day out for most of the world.
    /// </summary>
    public static DateOnly? LocalDate(long? unixMs, string? zoneId)
    {
        if (unixMs is not { } ms) return null;
        TimeZoneInfo zone;
        try { zone = zoneId is null ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(zoneId); }
        catch (TimeZoneNotFoundException) { zone = TimeZoneInfo.Utc; }
        catch (InvalidTimeZoneException) { zone = TimeZoneInfo.Utc; }
        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(ms), zone);
        return DateOnly.FromDateTime(local.DateTime);
    }

    public static string ContentHash(JsonElement raw) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw.GetRawText())));

    // ---- Style ----------------------------------------------------------------------------------------------------

    public static StyleInfo Style(JsonElement recipe)
    {
        var style = Child(recipe, "style");
        return new StyleInfo(Text(style, "name"), Text(style, "category"), Text(style, "categoryNumber"), Text(style, "styleLetter"), Text(style, "styleGuide"));
    }

    // ---- JSON helpers that tolerate gaps --------------------------------------------------------------------------

    public static JsonElement Child(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var c) && c.ValueKind == JsonValueKind.Object ? c : default;

    public static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object)
            : [];

    public static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s
        : e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var n) && n.ValueKind == JsonValueKind.Number ? n.GetRawText()
        : null;

    public static double? Number(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    public static int? Int(JsonElement e, string name) => Number(e, name) is { } d ? (int)d : null;

    public static long? Long(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l) ? l : null;

    public static bool Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
