using BrewTrack.Api.Platform.Rows;

namespace BrewTrack.Api.Ingredients;

/// <summary>The categories the dashboard reports on (decisions D5 and D7): malts, hops, yeast, adjuncts and salts, and styles.</summary>
public static class IngredientCategories
{
    public const string Malt = "malt";
    public const string Hop = "hop";
    public const string Yeast = "yeast";
    public const string Adjunct = "adjunct";
    public const string Style = "style";

    public static readonly string[] All = [Malt, Hop, Yeast, Adjunct, Style];

    /// <summary>The Brewfather ingredient kind (as the normaliser names it) for a category.</summary>
    public static string? FromKind(string kind) => kind switch
    {
        "fermentable" => Malt,
        "hop" => Hop,
        "yeast" => Yeast,
        "misc" => Adjunct,
        _ => null,
    };
}

/// <summary>
/// One ingredient line of one batch, derived from the raw Brewfather snapshot (Implementation Plan, stage 5). It is derived data:
/// it can be rebuilt at any time without calling Brewfather, so it is not exported, audited or undoable. Style rows have one row per batch.
/// </summary>
public sealed class IngredientUsageRow
{
    public Guid Id { get; set; }

    /// <summary>The Brewfather batch id (no foreign key: the cache is rebuilt on every sync).</summary>
    public string BatchId { get; set; } = "";

    /// <summary>The position of the line within its kind in the batch, so a line can be found again.</summary>
    public int LineNo { get; set; }

    public string Category { get; set; } = "";

    /// <summary>The name as Brewfather has it.</summary>
    public string Name { get; set; } = "";

    /// <summary>The normalised name, which groups are resolved from.</summary>
    public string Key { get; set; } = "";

    /// <summary>The amount used by the batch (D3), in <see cref="Unit"/>. Weights are grams, volumes millilitres, anything else its own unit.</summary>
    public double Amount { get; set; }

    public string Unit { get; set; } = "";

    /// <summary>The amount and unit exactly as Brewfather has them.</summary>
    public double SourceAmount { get; set; }

    public string? SourceUnit { get; set; }

    /// <summary>The inventory item the line points at: a secondary reference only, because one ingredient can have several.</summary>
    public string? InventoryId { get; set; }

    /// <summary>A line typed into the batch that is not in the user's inventory.</summary>
    public bool Local { get; set; }

    public DateTimeOffset DerivedAt { get; set; }
}

/// <summary>A named bucket that the variants of an ingredient (or style) are counted under. The user's maintained data, exported.</summary>
public sealed class IngredientGroupRow : IRow, IStamped
{
    public Guid Id { get; set; }

    public string Category { get; set; } = "";

    public string Name { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public uint Version { get; set; }
}

/// <summary>Says that a normalised name belongs to a group. One per (category, key).</summary>
public sealed class IngredientAliasRow : IRow, IStamped
{
    public Guid Id { get; set; }

    public string Category { get; set; } = "";

    public string Key { get; set; } = "";

    public Guid GroupId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public uint Version { get; set; }
}
