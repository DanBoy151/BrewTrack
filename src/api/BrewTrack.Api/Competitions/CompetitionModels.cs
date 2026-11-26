using System.Globalization;

namespace BrewTrack.Api.Competitions;

// ---- What the API returns -------------------------------------------------------------------------------------

public sealed record CompetitionDto(
    Guid Id, string Name, string? Location, string? Website, decimal? EntryFee, string? FeeCurrency, int? MaxEntries,
    string? ShippingDetails, string? EligibleStyles, IReadOnlyList<CompetitionCategory> Categories, DateOnly? EntryDeadline, DateOnly? JudgingDate, DateOnly? ShippingDeadline,
    DateOnly? ConditionBy, bool ConditionByIsManual, DateOnly? ProposedConditionBy,
    DateOnly? BrewBy, bool BrewByIsManual, DateOnly? ProposedBrewBy,
    bool CountsTowardBoty, string? Notes, int SeasonYear, int EntryCount, DateTimeOffset? RetiredAt, string Version)
{
    public static CompetitionDto From(CompetitionRow r, ResolvedChain chain, int entryCount) => new(
        r.Id, r.Name, r.Location, r.Website, r.EntryFee, r.FeeCurrency, r.MaxEntries, r.ShippingDetails, r.EligibleStyles, CompetitionCategories.Parse(r.Categories),
        r.EntryDeadline, r.JudgingDate, r.ShippingDeadline,
        chain.ConditionBy, chain.ConditionByIsManual, chain.ProposedConditionBy,
        chain.BrewBy, chain.BrewByIsManual, chain.ProposedBrewBy,
        r.CountsTowardBoty, r.Notes, CompetitionRules.SeasonYear(r), entryCount, r.RetiredAt,
        r.Version.ToString(CultureInfo.InvariantCulture));
}

/// <summary>A category a competition judges, and the styles (BJCP or typed in) that can be entered in it.</summary>
public sealed record CompetitionCategory(string Name, IReadOnlyList<string> Styles);

public sealed record ScoresheetDto(Guid Id, Guid EntryId, string Url, string? Title)
{
    public static ScoresheetDto From(ScoresheetLinkRow r) => new(r.Id, r.EntryId, r.Url, r.Title);
}

public sealed record EntryDto(
    Guid Id, Guid CompetitionId, string CompetitionName, int SeasonYear, bool CountsTowardBoty, Guid BrewId, string BrewName,
    string? Colour, string? Category, string? Style, string Status, string? Medal, int? Placing, decimal? Score, string? ResultNotes,
    string? Notes, int Points, IReadOnlyList<ScoresheetDto> Scoresheets, DateTimeOffset? RetiredAt, string Version);

public sealed record NotificationDto(
    Guid Id, string Kind, string SourceType, Guid SourceId, DateOnly DueDate, string Title, string? Detail,
    DateTimeOffset CreatedAt, DateTimeOffset? ShownAt, int DaysLeft, bool Passed, bool PopUp)
{
    public static NotificationDto From(NotificationRow r, DateOnly today) => new(
        r.Id, r.Kind, r.SourceType, r.SourceId, r.DueDate, r.Title, r.Detail, r.CreatedAt, r.ShownAt,
        r.DueDate.DayNumber - today.DayNumber, r.DueDate < today, CompetitionRules.IsPopupDue(r.ShownAt, r.DueDate, today));
}

/// <summary>A deadline flag on the brew calendar (the <c>layers.deadlines</c> list), pinned to the week the date falls in.</summary>
public sealed record DeadlineMarker(
    string Kind, DateOnly Date, DateOnly WeekStart, Guid CompetitionId, string CompetitionName, string Label, bool IsManual);

public sealed record MedalCounts(int Gold, int Silver, int Bronze)
{
    public int Total => Gold + Silver + Bronze;
}

public sealed record MedalRow(Guid CompetitionId, string CompetitionName, int SeasonYear, bool CountsTowardBoty, MedalCounts Medals);

/// <summary>The medal tally for a filter. <c>Year</c> and <c>CompetitionId</c> are null when not filtered (all time, all competitions).</summary>
public sealed record MedalTallyDto(int? Year, Guid? CompetitionId, MedalCounts Totals, IReadOnlyList<MedalRow> ByCompetition, IReadOnlyList<int> Years);

public sealed record BotyEntryDto(Guid EntryId, Guid CompetitionId, string CompetitionName, string BrewName, string? Category, string Medal, int Points);

/// <summary>Brewer of the Year for one season: the points, and the medals and entries that earned them. Only competitions that count are included.</summary>
public sealed record BotyDto(
    int Year, BotyPoints PointsPerMedal, int TotalPoints, MedalCounts Medals, int Competitions, IReadOnlyList<BotyEntryDto> Entries,
    IReadOnlyList<int> Years);

// ---- What clients send ----------------------------------------------------------------------------------------

public sealed record CompetitionRequest(
    string Name, string? Location, string? Website, decimal? EntryFee, string? FeeCurrency, int? MaxEntries, string? ShippingDetails,
    string? EligibleStyles, IReadOnlyList<CompetitionCategory>? Categories, DateOnly? EntryDeadline, DateOnly? JudgingDate, DateOnly? ShippingDeadline,
    DateOnly? ConditionBy, DateOnly? BrewBy, bool? CountsTowardBoty, string? Notes);

public sealed record CompetitionUpdateRequest(
    string Name, string? Location, string? Website, decimal? EntryFee, string? FeeCurrency, int? MaxEntries, string? ShippingDetails,
    string? EligibleStyles, IReadOnlyList<CompetitionCategory>? Categories, DateOnly? EntryDeadline, DateOnly? JudgingDate, DateOnly? ShippingDeadline,
    DateOnly? ConditionBy, DateOnly? BrewBy, bool? CountsTowardBoty, string? Notes, string Version);

public sealed record ResetDeadlinesRequest(IReadOnlyList<string> Fields, string Version);

public sealed record EntryRequest(Guid CompetitionId, Guid? BrewId, string? BfBatchId, string? Category, string? Style, string? Status, string? Notes);

public sealed record EntryUpdateRequest(Guid CompetitionId, string? Category, string? Style, string Status, string? Notes, string Version);

public sealed record ResultRequest(string? Medal, int? Placing, decimal? Score, string? ResultNotes, string Version);

public sealed record ScoresheetRequest(Guid EntryId, string Url, string? Title);

public sealed record ShownRequest(IReadOnlyList<Guid> Ids);
