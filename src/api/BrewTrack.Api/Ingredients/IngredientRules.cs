using System.Text;
using System.Text.Json;
using BrewTrack.Api.Integrations.Brewfather;

namespace BrewTrack.Api.Ingredients;

/// <summary>One ingredient line of a counted batch, ready for the report.</summary>
public sealed record UsageLine(string BatchId, int LineNo, string Category, string Name, string Key, double Amount, string Unit, double SourceAmount, string? SourceUnit, string? InventoryId, bool Local);

/// <summary>What the report needs to know about a batch, with the user's overrides already applied (V4 and V24).</summary>
public sealed record BatchFact(string Id, int? BatchNo, string Name, string Status, DateOnly? BrewDate, string? StyleName);

/// <summary>The group a normalised name has been assigned to.</summary>
public sealed record GroupRef(Guid Id, string Name);

public sealed record Total(string Unit, double Amount);

/// <summary>One line of the report: a group, or a normalised name that has not been assigned to one yet.</summary>
public sealed record ReportRow(string Ref, string Name, bool Assigned, int Batches, IReadOnlyList<Total> Totals, IReadOnlyList<string> Variants);

/// <summary>
/// The rules of the ingredient dashboard (Implementation Plan, stage 5): name normalisation (D4), which batches count (D1), the
/// year (D2), the amount used (D3) and the report itself. Pure, so a second implementation can check it and a rule change can be
/// re-derived from the raw snapshots without calling Brewfather.
/// </summary>
public static class IngredientRules
{
    /// <summary>Batches from Brewing onwards count (D1). Planning does not, and nor does a status the app does not know.</summary>
    public static readonly string[] CountedStatuses = ["Brewing", "Fermenting", "Conditioning", "Completed", "Archived"];

    public static bool IsCounted(string status) => CountedStatuses.Contains(status, StringComparer.OrdinalIgnoreCase);

    public const string NoStyle = "No style";

    // ---- Names (D4) -----------------------------------------------------------------------------------------------

    /// <summary>
    /// The key a name is grouped by: trimmed, case-folded, punctuation dropped, and bracketed annotations such as "(aged)", "(US)"
    /// or "(Bluestone)" stripped. Brackets that hold a number, such as "Crystal (60L)", are kept, because they tell malts apart.
    /// Spelling variants (Fuggle and Fuggles) and different names for one malt are not merged here: that is what groups are for.
    /// </summary>
    public static string NormaliseName(string? name)
    {
        var text = (name ?? "").Trim();
        text = StripAnnotations(text);
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            else if (ch is '\'' or '’' or '`') continue;
            else sb.Append(' ');
        }
        var key = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return key.Length > 0 ? key : "unnamed";
    }

    private static string StripAnnotations(string text)
    {
        var result = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            var open = text[i];
            var close = open == '(' ? ')' : open == '[' ? ']' : '\0';
            var end = close == '\0' ? -1 : text.IndexOf(close, i + 1);
            if (end > i && !text.AsSpan(i + 1, end - i - 1).ContainsAnyInRange('0', '9'))
            {
                i = end + 1;
                result.Append(' ');
                continue;
            }
            result.Append(open);
            i++;
        }
        return result.ToString();
    }

    // ---- Units (D6) -----------------------------------------------------------------------------------------------

    /// <summary>
    /// A weight becomes grams and a volume millilitres, so lines of one ingredient can be added up whatever unit Brewfather held them in.
    /// Anything else (packs, items) keeps its own unit and is totalled separately.
    /// </summary>
    public static (double Amount, string Unit) Canonical(double amount, string? unit)
    {
        var u = (unit ?? "").Trim().ToLowerInvariant();
        return u switch
        {
            "g" or "gram" or "grams" => (amount, "g"),
            "kg" or "kilogram" or "kilograms" => (amount * 1000, "g"),
            "mg" => (amount / 1000, "g"),
            "oz" or "ounce" or "ounces" => (amount * 28.349523125, "g"),
            "lb" or "lbs" or "pound" or "pounds" => (amount * 453.59237, "g"),
            "ml" or "millilitre" or "milliliter" => (amount, "ml"),
            "l" or "litre" or "liter" or "litres" or "liters" => (amount * 1000, "ml"),
            "tsp" or "teaspoon" => (amount * 4.92892159375, "ml"),
            "tbsp" or "tablespoon" => (amount * 14.78676478125, "ml"),
            "floz" or "fl oz" => (amount * 29.5735295625, "ml"),
            "" => (amount, "unit"),
            _ => (amount, u),
        };
    }

    // ---- Derivation (D3) ------------------------------------------------------------------------------------------

    private static readonly (string Kind, string Plural)[] Kinds =
        [("fermentable", "fermentables"), ("hop", "hops"), ("misc", "miscs"), ("yeast", "yeasts")];

    /// <summary>
    /// The ingredient lines of one raw Brewfather batch, one per line the batch holds (not merged, so each number can be traced to
    /// a line). The amount is what the batch used (D3), not what the recipe asked for. A line with no amount carries no usage.
    /// </summary>
    public static IReadOnlyList<UsageLine> Derive(JsonElement rawBatch, string batchId)
    {
        var lines = new List<UsageLine>();
        foreach (var (kind, plural) in Kinds)
        {
            var category = IngredientCategories.FromKind(kind)!;
            var number = 0;
            foreach (var local in new[] { false, true })
            {
                var key = $"batch{char.ToUpperInvariant(plural[0])}{plural[1..]}{(local ? "Local" : "")}";
                foreach (var item in BrewfatherNormaliser.Items(rawBatch, key))
                {
                    var line = number++;
                    var amount = BrewfatherNormaliser.Number(item, "amount") ?? 0;
                    if (amount <= 0) continue;
                    var name = (BrewfatherNormaliser.Text(item, "name") ?? "Unnamed").Trim();
                    var unit = BrewfatherNormaliser.ImpliedUnit(kind) ?? BrewfatherNormaliser.Text(item, "unit") ?? (kind == "yeast" ? "pkg" : null);
                    var (canonical, canonicalUnit) = Canonical(amount, unit);
                    lines.Add(new UsageLine(batchId, line, category, name, NormaliseName(name), Math.Round(canonical, 4), canonicalUnit, amount, unit,
                        BrewfatherNormaliser.Text(item, "_id"), local));
                }
            }
        }
        return lines;
    }

    // ---- The report -----------------------------------------------------------------------------------------------

    /// <summary>The years that have a counted, dated batch, newest first.</summary>
    public static IReadOnlyList<int> Years(IEnumerable<BatchFact> batches) =>
        batches.Where(b => IsCounted(b.Status) && b.BrewDate is not null).Select(b => b.BrewDate!.Value.Year).Distinct().OrderDescending().ToList();

    /// <summary>The counted batches for a year, or for every year (and undated batches) when <paramref name="year"/> is null.</summary>
    public static IReadOnlyList<BatchFact> Counted(IEnumerable<BatchFact> batches, int? year) =>
        batches.Where(b => IsCounted(b.Status) && (year is null || b.BrewDate?.Year == year)).ToList();

    public static string GroupRef(Guid id) => $"g:{id}";

    public static string KeyRef(string key) => $"k:{key}";

    /// <summary>
    /// One report per category. Lines resolve to their group through <paramref name="groupOf"/>, or stand alone under their normalised
    /// name. Styles are counted in batches, taking the style the batch reads as now (overrides applied).
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<ReportRow>> Report(
        IReadOnlyList<BatchFact> batches, IEnumerable<UsageLine> lines, Func<string, string, GroupRef?> groupOf)
    {
        var byId = batches.ToDictionary(b => b.Id);
        var rows = new List<(string Category, string Ref, string Name, bool Assigned, string BatchId, string Unit, double Amount, string Key, string Raw)>();
        foreach (var line in lines.Where(l => byId.ContainsKey(l.BatchId)))
        {
            var group = groupOf(line.Category, line.Key);
            rows.Add((line.Category, group is null ? KeyRef(line.Key) : GroupRef(group.Id), group?.Name ?? line.Name, group is not null, line.BatchId, line.Unit, line.Amount, line.Key, line.Name));
        }
        foreach (var batch in batches)
        {
            var style = string.IsNullOrWhiteSpace(batch.StyleName) ? NoStyle : batch.StyleName.Trim();
            var key = NormaliseName(style);
            var group = groupOf(IngredientCategories.Style, key);
            rows.Add((IngredientCategories.Style, group is null ? KeyRef(key) : GroupRef(group.Id), group?.Name ?? style, group is not null, batch.Id, "batch", 1, key, style));
        }

        var result = new Dictionary<string, IReadOnlyList<ReportRow>>();
        foreach (var category in IngredientCategories.All)
        {
            var report = rows.Where(r => r.Category == category).GroupBy(r => r.Ref).Select(g =>
            {
                var assigned = g.First().Assigned;
                // An unassigned row is named after the spelling used most. On a tie the shorter, not all-capitals one wins, so it reads naturally.
                var name = assigned ? g.First().Name : g.GroupBy(x => x.Raw).OrderByDescending(x => x.Count()).ThenBy(x => x.Key == x.Key.ToUpperInvariant() ? 1 : 0).ThenBy(x => x.Key.Length).ThenBy(x => x.Key, StringComparer.Ordinal).First().Key;
                var totals = g.GroupBy(x => x.Unit).OrderBy(x => x.Key, StringComparer.Ordinal).Select(u => new Total(u.Key, Math.Round(u.Sum(x => x.Amount), 4))).ToList();
                var variants = g.Select(x => x.Raw).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
                return new ReportRow(g.Key, name, assigned, g.Select(x => x.BatchId).Distinct().Count(), totals, variants);
            }).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Ref, StringComparer.Ordinal).ToList();
            result[category] = report;
        }
        return result;
    }
}
