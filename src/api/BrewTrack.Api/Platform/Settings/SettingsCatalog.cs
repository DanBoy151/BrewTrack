using System.Text.Json;
using System.Text.Json.Nodes;

namespace BrewTrack.Api.Platform.Settings;

public sealed record SettingDefinition(string Key, Func<JsonNode> Default, Func<JsonElement, string?> Validate);

/// <summary>
/// Every setting the application knows, with its default and its validation (Data Model, section 3.1).
/// Unknown keys and wrong value types are rejected. Secrets such as the Brewfather key are not settings.
/// </summary>
public sealed class SettingsCatalog
{
    private readonly Dictionary<string, SettingDefinition> _definitions;

    public SettingsCatalog(string defaultTimeZone)
    {
        var list = new[]
        {
            Def("units.system", "metric", OneOf("metric", "imperial")),
            Def("ui.theme", "system", OneOf("system", "light", "dark")),
            Def("time.zone", defaultTimeZone, TimeZone),
            Def("calendar.default_range", "12w", OneOf("12w", "month", "quarter", "half_year", "year")),
            Def("calendar.default_duration_weeks", 3, IntBetween(1, 52)),
            Def("sync.interval_minutes", 180, IntBetween(5, 1440)),
            Def("competition.condition_lead_weeks", 3, IntBetween(0, 26)),
            Def("competition.brew_lead_weeks", 3, IntBetween(0, 26)),
            new SettingDefinition("competition.boty_points",
                () => new JsonObject { ["gold"] = 3, ["silver"] = 2, ["bronze"] = 1 }, BotyPoints),
            Def("notifications.lead_days", 7, IntBetween(0, 60)),
            Def("planning.order_lead_weeks", 2, IntBetween(0, 26)),
        };
        _definitions = list.ToDictionary(d => d.Key);
    }

    public IReadOnlyDictionary<string, SettingDefinition> Definitions => _definitions;

    /// <summary>Returns null when valid, otherwise a message for the field.</summary>
    public string? Validate(string key, JsonElement value) =>
        _definitions.TryGetValue(key, out var def) ? def.Validate(value) : "Unknown setting.";

    private static SettingDefinition Def(string key, string value, Func<JsonElement, string?> validate) =>
        new(key, () => JsonValue.Create(value), validate);

    private static SettingDefinition Def(string key, int value, Func<JsonElement, string?> validate) =>
        new(key, () => JsonValue.Create(value), validate);

    private static Func<JsonElement, string?> OneOf(params string[] allowed) => value =>
        value.ValueKind == JsonValueKind.String && allowed.Contains(value.GetString())
            ? null
            : $"Must be one of: {string.Join(", ", allowed)}.";

    private static Func<JsonElement, string?> IntBetween(int min, int max) => value =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) && n >= min && n <= max
            ? null
            : $"Must be a whole number from {min} to {max}.";

    private static string? TimeZone(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            return "Must be a time zone id.";
        try
        {
            TimeZoneInfo.FindSystemTimeZoneById(value.GetString()!);
            return null;
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return "Unknown time zone.";
        }
    }

    private static string? BotyPoints(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) return "Must be an object with gold, silver and bronze.";
        var names = value.EnumerateObject().Select(p => p.Name).Order().ToArray();
        if (!names.SequenceEqual(["bronze", "gold", "silver"])) return "Must have exactly gold, silver and bronze.";
        foreach (var p in value.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetInt32(out var n) || n < 0)
                return "Points must be whole numbers of zero or more.";
        }
        return null;
    }
}
