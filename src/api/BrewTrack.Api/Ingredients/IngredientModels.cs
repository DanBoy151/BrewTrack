using System.Globalization;

namespace BrewTrack.Api.Ingredients;

public sealed record AliasDto(Guid Id, string Key, string Version);

public sealed record GroupDto(Guid Id, string Category, string Name, IReadOnlyList<AliasDto> Aliases, string Version)
{
    public static GroupDto From(IngredientGroupRow r, IReadOnlyList<AliasDto> aliases) =>
        new(r.Id, r.Category, r.Name, aliases, r.Version.ToString(CultureInfo.InvariantCulture));
}

public sealed record GroupRequest(string Category, string Name);

public sealed record RenameGroupRequest(string Name, string Version);

public sealed record MergeGroupsRequest(Guid TargetId);

public sealed record AssignAliasRequest(string Category, string Name, Guid? GroupId);

public sealed record ReportRowDto(string Ref, string Name, bool Assigned, int Batches, IReadOnlyList<Total> Totals, IReadOnlyList<string> Variants);

/// <summary>
/// The report for a year, or for every year when <c>Year</c> is null. <c>Batches</c> is how many batches count (D1), and
/// <c>Years</c> the years that have one. Amounts are grams and millilitres; other units stay as Brewfather has them. The screen converts for display (D6).
/// </summary>
public sealed record ReportDto(int? Year, IReadOnlyList<int> Years, int Batches, IReadOnlyDictionary<string, IReadOnlyList<ReportRowDto>> Categories);

/// <summary>A name that has not been assigned to a group yet.</summary>
public sealed record NeedsGroupingDto(string Category, string Key, string Name, int Batches, IReadOnlyList<Total> Totals, IReadOnlyList<string> Variants);

/// <summary>The batch line behind a number in the report, so each total can be traced to where it came from.</summary>
public sealed record UsageLineDto(
    string BatchId, int? BatchNo, string BatchName, DateOnly? BrewDate, string Name, double Amount, string Unit,
    double SourceAmount, string? SourceUnit, string? InventoryId, bool Local);

public sealed record ChartSlice(string Name, double Value);

/// <summary>Pie chart data (D7): the styles by number of batches, and the hops by grams.</summary>
public sealed record ChartsDto(int? Year, IReadOnlyList<ChartSlice> Styles, IReadOnlyList<ChartSlice> Hops);

public sealed record RederiveResult(int Batches, int Lines);
