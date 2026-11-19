using System.Globalization;
using BrewTrack.Api.Integrations.Brewfather;

namespace BrewTrack.Api.Integrations;

public sealed record OverrideDto(
    Guid Id, string EntityType, string EntityId, string Field, string Value, string? UpstreamValue, string? DriftValue, string Version)
{
    public static OverrideDto From(OverrideRow r) =>
        new(r.Id, r.EntityType, r.EntityId, r.Field, r.Value, r.UpstreamValue, r.DriftValue, r.Version.ToString(CultureInfo.InvariantCulture));
}

/// <summary>What Brewfather itself says for the fields that can be overridden, so the screen can show both.</summary>
public sealed record UpstreamBatch(string Name, DateOnly? BrewDate, string? StyleName);

public sealed record UpstreamRecipe(string Name, string? StyleName);

public sealed record BatchDto(
    string Id, int? BatchNo, string Name, string Status, bool Hidden, bool Archived, DateOnly? BrewDate, string? StyleName,
    string? StyleCategory, string? StyleCategoryNumber, string? StyleLetter, string? StyleGuide, string? RecipeId, double? BatchSizeL,
    double? EstimatedOg, double? EstimatedFg, double? EstimatedIbu, double? EstimatedColour, double? MeasuredOg, double? MeasuredAbv,
    Guid? BrewId, string? BrewName, UpstreamBatch Upstream, IReadOnlyList<OverrideDto> Overrides, bool HasDrift, DateTimeOffset SyncedAt);

public sealed record ReadingDto(DateTimeOffset At, double? Sg, double? Temp, string? Comment, string? Type);

public sealed record ReadingsDto(DateTimeOffset FetchedAt, IReadOnlyList<ReadingDto> Rows);

/// <summary>A batch in progress with its newest reading, for the dashboard. Readings are sparse manual entries, so only the latest is shown.</summary>
public sealed record CurrentBatchDto(BatchDto Batch, ReadingDto? Latest, int ReadingCount, DateTimeOffset? ReadingsFetchedAt);

public sealed record BatchDetailDto(BatchDto Batch, IReadOnlyList<IngredientLine> Ingredients, ReadingsDto? Readings);

public sealed record RecipeDto(
    string Id, string Name, string? StyleName, string? StyleCategory, string? StyleCategoryNumber, string? StyleLetter, string? StyleGuide,
    double? BatchSizeL, double? Og, double? Fg, double? Abv, double? Ibu, double? Colour, UpstreamRecipe Upstream,
    IReadOnlyList<OverrideDto> Overrides, bool HasDrift, DateTimeOffset SyncedAt);

public sealed record RecipeDetailDto(RecipeDto Recipe, IReadOnlyList<IngredientLine> Ingredients);

public sealed record InventoryItemDto(string Type, string Id, string Name, double? Amount, string? Unit);

public sealed record OverrideRequest(string EntityType, string EntityId, string Field, string Value);

public sealed record VersionOnlyRequest(string Version);
