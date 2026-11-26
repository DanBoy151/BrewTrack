using System.Globalization;

namespace BrewTrack.Api.Kegs;

// ---- What the API returns -------------------------------------------------------------------------------------

public sealed record KegDto(
    Guid Id, string Name, decimal VolumeL, string Type, string? Notes, int SortOrder, DateTimeOffset? RetiredAt, string Version)
{
    public static KegDto From(KegRow r) =>
        new(r.Id, r.Name, r.VolumeL, r.Type, r.Notes, r.SortOrder, r.RetiredAt, r.Version.ToString(CultureInfo.InvariantCulture));
}

public sealed record KegFillDto(
    Guid Id, Guid KegId, Guid? BrewId, string? Label, string Beer, string? Colour, decimal VolumeL, DateOnly FilledWeek,
    DateOnly? ExpectedEmptyWeek, DateTimeOffset? EstimatedEmptyAt, DateOnly? EmptiedWeek, DateOnly? LastWeek, string Status,
    string? Notes, string Version)
{
    /// <param name="beer">The brew's name, or the label when there is no brew. Looked up by the caller.</param>
    public static KegFillDto From(KegFillRow r, string beer, string? colour) => new(
        r.Id, r.KegId, r.BrewId, r.Label, beer, colour, r.VolumeL, r.FilledWeek, r.ExpectedEmptyWeek, r.EstimatedEmptyAt,
        r.EmptiedWeek, KegRules.LastWeek(r.FilledWeek, r.EmptiedWeek, r.EstimatedEmptyAt, r.ExpectedEmptyWeek), r.Status,
        r.Notes, r.Version.ToString(CultureInfo.InvariantCulture));
}

public sealed record KegLoanDto(
    Guid Id, Guid KegId, string KegName, string Borrower, DateOnly DateOut, DateOnly ExpectedReturn, DateOnly? ReturnedOn,
    string? Notes, bool Overdue, int DaysOverdue, string Version)
{
    public static KegLoanDto From(KegLoanRow r, string kegName, DateOnly today) => new(
        r.Id, r.KegId, kegName, r.Borrower, r.DateOut, r.ExpectedReturn, r.ReturnedOn, r.Notes,
        KegRules.IsOverdue(r.ExpectedReturn, r.ReturnedOn, today), KegRules.DaysOverdue(r.ExpectedReturn, r.ReturnedOn, today),
        r.Version.ToString(CultureInfo.InvariantCulture));
}

public sealed record OnTapDto(Guid TapId, string TapName, Guid FillId);

public sealed record KegDetailDto(KegDto Keg, KegFillDto? CurrentFill, KegLoanDto? OpenLoan, OnTapDto? OnTap);

public sealed record GridWeek(DateOnly WeekStart, int IsoYear, int IsoWeek, bool IsCurrent);

public sealed record GridCellDto(DateOnly WeekStart, string State, Guid? FillId, string? Beer, string? Colour, bool Overlap);

public sealed record GridLoanDto(Guid Id, string Borrower, DateOnly DateOut, DateOnly ExpectedReturn, bool Overdue);

/// <summary>The fill in a keg this week, whatever weeks the grid is showing, so a row can say what is in the keg at a glance.</summary>
public sealed record GridCurrentDto(Guid FillId, string Beer, string? Colour, DateOnly FilledWeek);

public sealed record GridRowDto(KegDto Keg, GridLoanDto? Loan, OnTapDto? OnTap, GridCurrentDto? Current, IReadOnlyList<GridCellDto> Cells);

/// <summary>A fill expected to run out soon. <c>Late</c> means its expected week has passed and it is not marked emptied.</summary>
public sealed record EmptySoonDto(KegFillDto Fill, string KegName, DateOnly LastWeek, bool Late, OnTapDto? OnTap);

public sealed record KegGridResponse(DateOnly From, IReadOnlyList<GridWeek> Weeks, IReadOnlyList<GridRowDto> Rows);

// ---- What clients send ----------------------------------------------------------------------------------------

public sealed record KegRequest(string Name, decimal VolumeL, string Type, string? Notes);

public sealed record KegUpdateRequest(string Name, decimal VolumeL, string Type, string? Notes, string Version);

public sealed record FillRequest(
    Guid KegId, Guid? BrewId, string? Label, decimal VolumeL, DateOnly FilledWeek, DateOnly? ExpectedEmptyWeek,
    string? Status, string? Notes);

public sealed record FillUpdateRequest(
    Guid KegId, Guid? BrewId, string? Label, decimal VolumeL, DateOnly FilledWeek, DateOnly? ExpectedEmptyWeek,
    string Status, DateOnly? EmptiedWeek, string? Notes, string Version);

public sealed record SplitFillItem(Guid KegId, decimal VolumeL, DateOnly FilledWeek, DateOnly? ExpectedEmptyWeek, string? Status, string? Notes);

public sealed record SplitFillsRequest(IReadOnlyList<SplitFillItem> Fills);

public sealed record EmptyFillRequest(DateOnly? EmptiedWeek, string Version);

public sealed record LoanRequest(string Borrower, DateOnly DateOut, DateOnly ExpectedReturn, string? Notes);

public sealed record LoanUpdateRequest(string Borrower, DateOnly DateOut, DateOnly ExpectedReturn, string? Notes, string Version);

public sealed record ReturnLoanRequest(DateOnly? ReturnedOn, string Version);
