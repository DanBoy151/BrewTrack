using BrewTrack.Api.Platform.Rows;

namespace BrewTrack.Api.Integrations;

/// <summary>
/// The cache of one Brewfather batch (Data Model, section 8). Rebuilt from Brewfather on each sync and never exported:
/// it re-syncs, so a restore does not need it. The raw JSON is in <see cref="BfRawSnapshotRow"/>.
/// </summary>
public sealed class BfBatchRow
{
    public string Id { get; set; } = "";

    public int? BatchNo { get; set; }

    /// <summary>The recipe's name when the batch has one, since Brewfather's own batch name is usually just "Batch".</summary>
    public string Name { get; set; } = "";

    public string Status { get; set; } = "";

    public bool Hidden { get; set; }

    public bool Archived { get; set; }

    /// <summary>The brew date as a local calendar date in the configured time zone (decision D2).</summary>
    public DateOnly? BrewDate { get; set; }

    public DateTimeOffset? BottlingAt { get; set; }

    public string? RecipeId { get; set; }

    public string? StyleName { get; set; }

    public string? StyleCategory { get; set; }

    public string? StyleCategoryNumber { get; set; }

    public string? StyleLetter { get; set; }

    public string? StyleGuide { get; set; }

    public double? BatchSizeL { get; set; }

    public double? EstimatedOg { get; set; }

    public double? EstimatedFg { get; set; }

    public double? EstimatedIbu { get; set; }

    public double? EstimatedColour { get; set; }

    public double? MeasuredOg { get; set; }

    public double? MeasuredAbv { get; set; }

    /// <summary>Brewfather's revision of the batch, compared first to decide whether anything changed.</summary>
    public string Rev { get; set; } = "";

    public long TimestampMs { get; set; }

    /// <summary>A hash of the raw JSON, the fallback when the revision cannot be trusted.</summary>
    public string ContentHash { get; set; } = "";

    /// <summary>The merged ingredient lines as JSON (<see cref="IngredientLine"/>).</summary>
    public string Ingredients { get; set; } = "[]";

    public DateTimeOffset SyncedAt { get; set; }
}

public sealed class BfRecipeRow
{
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    public string? StyleName { get; set; }

    public string? StyleCategory { get; set; }

    public string? StyleCategoryNumber { get; set; }

    public string? StyleLetter { get; set; }

    public string? StyleGuide { get; set; }

    public double? BatchSizeL { get; set; }

    public double? Og { get; set; }

    public double? Fg { get; set; }

    public double? Abv { get; set; }

    public double? Ibu { get; set; }

    public double? Colour { get; set; }

    public string Rev { get; set; } = "";

    public long TimestampMs { get; set; }

    public string ContentHash { get; set; } = "";

    public string Ingredients { get; set; } = "[]";

    public DateTimeOffset SyncedAt { get; set; }
}

/// <summary>The raw Brewfather JSON for a cached batch or recipe, kept so the normaliser can be improved without calling Brewfather again.</summary>
public sealed class BfRawSnapshotRow
{
    public string EntityType { get; set; } = "";

    public string EntityId { get; set; } = "";

    public string Raw { get; set; } = "{}";

    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class BfInventoryItemRow
{
    /// <summary><c>fermentables</c>, <c>hops</c>, <c>miscs</c> or <c>yeasts</c>.</summary>
    public string Type { get; set; } = "";

    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    public double? Amount { get; set; }

    /// <summary>Stated explicitly: hops are grams and fermentables kilograms (implied by the API), yeasts and miscs carry their own.</summary>
    public string? Unit { get; set; }

    public string Raw { get; set; } = "{}";

    public DateTimeOffset SyncedAt { get; set; }
}

/// <summary>The readings Brewfather holds for one batch, as the raw rows, and when they were last fetched.</summary>
public sealed class BfReadingRow
{
    public string BatchId { get; set; } = "";

    public string Readings { get; set; } = "[]";

    public DateTimeOffset FetchedAt { get; set; }
}

/// <summary>How a provider is doing (API Outline, section 4: the status banner reads this).</summary>
public sealed class ProviderHealthRow
{
    public string ProviderId { get; set; } = "";

    public string State { get; set; } = ProviderStates.Unknown;

    public DateTimeOffset? LastSuccessAt { get; set; }

    public DateTimeOffset? LastAttemptAt { get; set; }

    public string? LastError { get; set; }

    public int ConsecutiveFailures { get; set; }
}

public static class ProviderStates
{
    public const string Unknown = "unknown";
    public const string Healthy = "healthy";
    public const string Degraded = "degraded";
    public const string Down = "down";
    public const string Unconfigured = "unconfigured";
}

/// <summary>
/// A value the user has set over what Brewfather says (decisions V4 and V24). The read path is override first, then
/// upstream. <see cref="UpstreamValue"/> is what Brewfather said when the override was made, and <see cref="DriftValue"/>
/// is set when Brewfather has since said something different, until the user chooses to keep their value or accept the new one.
/// </summary>
public sealed class OverrideRow : IRow, IStamped
{
    public Guid Id { get; set; }

    /// <summary><c>bf_batch</c> or <c>bf_recipe</c>.</summary>
    public string EntityType { get; set; } = "";

    /// <summary>The Brewfather id, as text (there is no foreign key, Data Model section 7.2).</summary>
    public string EntityId { get; set; } = "";

    public string Field { get; set; } = "";

    public string Value { get; set; } = "";

    public string? UpstreamValue { get; set; }

    public string? DriftValue { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public uint Version { get; set; }
}

public static class OverrideTargets
{
    public const string Batch = "bf_batch";
    public const string Recipe = "bf_recipe";

    public static readonly IReadOnlyDictionary<string, string[]> Fields = new Dictionary<string, string[]>
    {
        [Batch] = ["name", "brewDate", "styleName"],
        [Recipe] = ["name", "styleName"],
    };

    public static bool IsAllowed(string entityType, string field) => Fields.TryGetValue(entityType, out var f) && f.Contains(field);
}
