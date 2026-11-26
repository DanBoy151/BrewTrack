using System.Text.Json;
using BrewTrack.Api.Common;

namespace BrewTrack.Api.Competitions;

/// <summary>
/// The categories a competition judges, and the styles that can be entered in each. They are kept as JSON on the competition
/// row. When a competition has none, an entry's category and style are free text, as before.
/// </summary>
public static class CompetitionCategories
{
    public const int MaxCategories = 100;
    public const int MaxStyles = 200;
    public const int MaxNameLength = CompetitionValidation.MaxName;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<CompetitionCategory> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<CompetitionCategory>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>The stored form: trimmed, with blank and repeated names dropped, or null when there are no categories.</summary>
    public static string? Serialise(IReadOnlyList<CompetitionCategory>? categories)
    {
        var clean = Clean(categories);
        return clean.Count == 0 ? null : JsonSerializer.Serialize(clean, Json);
    }

    public static List<CompetitionCategory> Clean(IReadOnlyList<CompetitionCategory>? categories)
    {
        var result = new List<CompetitionCategory>();
        foreach (var category in categories ?? [])
        {
            var name = category.Name?.Trim();
            if (string.IsNullOrEmpty(name) || result.Any(c => Same(c.Name, name))) continue;
            var styles = new List<string>();
            foreach (var style in category.Styles ?? [])
            {
                var s = style?.Trim();
                if (!string.IsNullOrEmpty(s) && !styles.Any(x => Same(x, s))) styles.Add(s);
            }

            result.Add(new CompetitionCategory(name, styles));
        }

        return result;
    }

    /// <summary>The message for the first thing wrong with a set of categories, or null when they are fine.</summary>
    public static string? Validate(IReadOnlyList<CompetitionCategory>? categories)
    {
        if (categories is null) return null;
        if (categories.Count > MaxCategories) return $"Use {MaxCategories} categories or fewer.";
        foreach (var category in categories)
        {
            var name = category.Name?.Trim();
            if (string.IsNullOrEmpty(name)) return "Every category needs a name.";
            if (name.Length > MaxNameLength) return $"Category names must be {MaxNameLength} characters or fewer.";
            if (categories.Count(c => Same(c.Name?.Trim(), name)) > 1) return $"“{name}” is listed more than once.";
            var styles = category.Styles ?? [];
            if (styles.Count > MaxStyles) return $"Use {MaxStyles} styles or fewer in a category.";
            if (styles.Any(s => (s?.Trim().Length ?? 0) > MaxNameLength)) return $"Style names must be {MaxNameLength} characters or fewer.";
        }

        return null;
    }

    /// <summary>
    /// A competition that has set up categories only takes entries in them. An entry may leave the category blank, but a category it
    /// names, and a style it names, must be ones the competition configured.
    /// </summary>
    public static void CheckEntry(CompetitionRow competition, string? category, string? style)
    {
        var configured = Parse(competition.Categories);
        if (configured.Count == 0) return;

        var errors = new Dictionary<string, string[]>();
        var match = string.IsNullOrWhiteSpace(category) ? null : configured.FirstOrDefault(c => Same(c.Name, category.Trim()));
        if (!string.IsNullOrWhiteSpace(category) && match is null)
            errors["category"] = [$"{competition.Name} does not have a category called “{category.Trim()}”."];
        if (!string.IsNullOrWhiteSpace(style))
        {
            if (match is null && string.IsNullOrWhiteSpace(category)) errors["style"] = ["Choose a category before a style."];
            else if (match is not null && !match.Styles.Any(s => Same(s, style.Trim())))
                errors["style"] = [$"“{style.Trim()}” is not one of the styles in {match.Name}."];
        }

        if (errors.Count > 0) throw AppException.Validation(errors);
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
