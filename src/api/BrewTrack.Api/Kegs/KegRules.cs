namespace BrewTrack.Api.Kegs;

public enum CellState
{
    Empty,
    Occupied,
    NewlyFilled,
}

/// <summary>The weeks one fill covers. <c>LastWeek</c> is the Monday of the last week the keg is in use, or null when open-ended.</summary>
public readonly record struct FillSpan(Guid Id, DateOnly FilledWeek, DateOnly? LastWeek, DateTimeOffset CreatedAt)
{
    public bool Covers(DateOnly week) => FilledWeek <= week && (LastWeek is not { } last || week <= last);

    /// <summary>Two fills overlap when some week is covered by both. An open end runs on for ever.</summary>
    public bool Overlaps(FillSpan other) =>
        (LastWeek is not { } last || other.FilledWeek <= last) && (other.LastWeek is not { } otherLast || FilledWeek <= otherLast);
}

public sealed record GridCell(DateOnly WeekStart, CellState State, Guid? FillId, bool Overlap);

/// <summary>The keg rules that need no database (Data Model, sections 5.2 and 5.3). Handlers and the grid read model call these.</summary>
public static class KegRules
{
    public const int DefaultGridWeeks = 8;
    public const int MaxGridWeeks = 26;
    public const decimal MaxVolume = 9999.99m;

    /// <summary>
    /// The last week a fill occupies: the week it was emptied, otherwise the scale estimate's week, otherwise the week the
    /// user expects it to run out (K6: the estimate overrides the manual value). Null means the fill is open-ended.
    /// The result is never before the week of filling.
    /// </summary>
    public static DateOnly? LastWeek(DateOnly filledWeek, DateOnly? emptiedWeek, DateTimeOffset? estimatedEmptyAt, DateOnly? expectedEmptyWeek)
    {
        DateOnly? estimatedWeek = estimatedEmptyAt is { } at ? Common.IsoWeek.MondayOf(DateOnly.FromDateTime(at.UtcDateTime)) : null;
        var last = emptiedWeek ?? estimatedWeek ?? expectedEmptyWeek;
        return last is { } l && l < filledWeek ? filledWeek : last;
    }

    /// <summary>
    /// The fills with a known last week on or before the end of the window (this week plus <paramref name="withinWeeks"/>). Open-ended
    /// fills are left out, since nothing says when they will run out.
    /// </summary>
    public static IReadOnlyList<Guid> EmptySoon(IReadOnlyList<FillSpan> fills, DateOnly currentMonday, int withinWeeks)
    {
        var limit = currentMonday.AddDays(7 * withinWeeks);
        return fills.Where(f => f.LastWeek is { } last && last <= limit).Select(f => f.Id).ToList();
    }

    public static FillSpan SpanOf(KegFillRow fill) =>
        new(fill.Id, fill.FilledWeek, LastWeek(fill.FilledWeek, fill.EmptiedWeek, fill.EstimatedEmptyAt, fill.ExpectedEmptyWeek), fill.CreatedAt);

    /// <summary>
    /// One cell per week. When two fills cover a week the most recent fill is shown and the cell is marked as an overlap.
    /// A cell is newly filled in the fill's own week, occupied in the weeks after, and empty when no fill covers it.
    /// </summary>
    public static IReadOnlyList<GridCell> Cells(IReadOnlyList<FillSpan> fills, IReadOnlyList<DateOnly> weeks)
    {
        var cells = new List<GridCell>(weeks.Count);
        foreach (var week in weeks)
        {
            var covering = fills.Where(f => f.Covers(week)).ToList();
            if (covering.Count == 0)
            {
                cells.Add(new GridCell(week, CellState.Empty, null, false));
                continue;
            }
            var shown = covering.OrderByDescending(f => f.FilledWeek).ThenByDescending(f => f.CreatedAt).ThenByDescending(f => f.Id).First();
            cells.Add(new GridCell(week, shown.FilledWeek == week ? CellState.NewlyFilled : CellState.Occupied, shown.Id, covering.Count > 1));
        }
        return cells;
    }

    /// <summary>Ids of the other fills that cover a week the candidate also covers (K4: a warning, never an error).</summary>
    public static IReadOnlyList<Guid> OverlappingFills(FillSpan candidate, IEnumerable<FillSpan> others) =>
        others.Where(o => o.Id != candidate.Id && o.Overlaps(candidate)).Select(o => o.Id).ToList();

    /// <summary>A loan is overdue while it is still out and the expected return date has passed.</summary>
    public static bool IsOverdue(DateOnly expectedReturn, DateOnly? returnedOn, DateOnly today) => returnedOn is null && expectedReturn < today;

    /// <summary>Whole days late, or 0 when not overdue.</summary>
    public static int DaysOverdue(DateOnly expectedReturn, DateOnly? returnedOn, DateOnly today) =>
        IsOverdue(expectedReturn, returnedOn, today) ? today.DayNumber - expectedReturn.DayNumber : 0;

    public static bool ExceedsKeg(decimal fillVolume, decimal kegVolume) => fillVolume > kegVolume;

    /// <summary>
    /// What the status and emptied week of a fill become after an edit. A fill is emptied exactly when it has an emptied
    /// week: choosing <c>emptied</c> without one uses <paramref name="defaultEmptiedWeek"/> (this week, but never before
    /// the fill), and any other status clears it. Status may move in any direction (K4).
    /// </summary>
    public static (string Status, DateOnly? EmptiedWeek) ResolveEmptied(
        string status, DateOnly? requestedEmptiedWeek, DateOnly filledWeek, DateOnly defaultEmptiedWeek) =>
        status == FillStatus.Emptied
            ? (status, requestedEmptiedWeek ?? (defaultEmptiedWeek < filledWeek ? filledWeek : defaultEmptiedWeek))
            : (status, null);
}
