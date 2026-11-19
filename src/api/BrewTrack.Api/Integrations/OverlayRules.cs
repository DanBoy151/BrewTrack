using System.Globalization;

namespace BrewTrack.Api.Integrations;

/// <summary>
/// The overlay rules (decisions V4 and V24): what a field reads as, and what happens to an override when Brewfather changes.
/// Nothing here is automatic. A change upstream is flagged as drift and waits for the user to keep their value or accept the new one.
/// </summary>
public static class OverlayRules
{
    /// <summary>The cached (upstream) value of an overridable field, as text.</summary>
    public static string? BatchValue(BfBatchRow row, string field) => field switch
    {
        "name" => row.Name,
        "brewDate" => row.BrewDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        "styleName" => row.StyleName,
        _ => null,
    };

    public static string? RecipeValue(BfRecipeRow row, string field) => field switch
    {
        "name" => row.Name,
        "styleName" => row.StyleName,
        _ => null,
    };

    /// <summary>The value to show: the override if there is one, otherwise what Brewfather says.</summary>
    public static string? Effective(string? upstream, OverrideRow? overrideRow) => overrideRow?.Value ?? upstream;

    /// <summary>
    /// Compares an override with what Brewfather now says. Same as when the override was made: nothing to do. Brewfather now agrees
    /// with the user's value: the baseline moves quietly. Anything else: drift, to be resolved by the user.
    /// Returns true when the row changed.
    /// </summary>
    public static bool DetectDrift(OverrideRow row, string? newUpstream, DateTimeOffset at)
    {
        var before = (row.UpstreamValue, row.DriftValue);
        if (newUpstream == row.UpstreamValue)
        {
            row.DriftValue = null;   // upstream is back to what it was
        }
        else if (newUpstream == row.Value)
        {
            row.UpstreamValue = newUpstream;
            row.DriftValue = null;
        }
        else
        {
            row.DriftValue = newUpstream;
        }
        if (before == (row.UpstreamValue, row.DriftValue)) return false;
        row.UpdatedAt = at;
        return true;
    }

    /// <summary>"Keep my value": the user's value stays and Brewfather's new value becomes the baseline.</summary>
    public static void Keep(OverrideRow row)
    {
        row.UpstreamValue = row.DriftValue ?? row.UpstreamValue;
        row.DriftValue = null;
    }

    /// <summary>Whether a value is acceptable for an overridable field. Returns an error message, or null.</summary>
    public static string? Validate(string entityType, string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "A value is required. To go back to Brewfather's value, clear the override.";
        if (value.Length > 120) return "Must be 120 characters or fewer.";
        if (field == "brewDate" && !DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            return "Must be a date like 2026-11-23.";
        return null;
    }
}
