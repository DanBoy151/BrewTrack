using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Brews;

/// <summary>The read side of the brews module: the calendar read model and the plain lists (API Outline, section 5).</summary>
public sealed class BrewReader(BrewTrackDb db, BrewSupport support, IEnumerable<IDeadlineLayerSource> deadlineSources)
{
    public async Task<CalendarResponse> GetCalendarAsync(DateOnly from, DateOnly to, bool includeRetired, CancellationToken cancellationToken)
    {
        if (!IsoWeek.IsMonday(from) || !IsoWeek.IsMonday(to))
        {
            throw new AppException("NOT_A_MONDAY", 400, "Weeks start on a Monday", "from and to must both be Mondays.",
                new Dictionary<string, string[]> { ["from"] = ["Must be a Monday."], ["to"] = ["Must be a Monday."] });
        }
        if (to < from) throw Invalid("to", "to must not be before from.");
        var weekCount = ((to.DayNumber - from.DayNumber) / 7) + 1;
        if (weekCount > BrewRules.MaxCalendarWeeks) throw Invalid("to", $"The span is limited to {BrewRules.MaxCalendarWeeks} weeks.");

        var today = await support.CurrentMondayAsync(cancellationToken);
        var rangeEnd = to.AddDays(7);   // `to` is the last week shown, inclusive

        var brewRows = await db.Brews.AsNoTracking()
            .Where(x => x.DeletedAt == null && x.FermenterId != null && x.StartWeek < rangeEnd)
            .ToListAsync(cancellationToken);
        brewRows = brewRows.Where(b => b.Slot!.Value.EndWeek > from).OrderBy(b => b.StartWeek).ThenBy(b => b.CreatedAt).ToList();

        var fermenterIdsInRange = brewRows.Select(b => b.FermenterId!.Value).ToHashSet();
        var fermenterRows = await db.Fermenters.AsNoTracking()
            .OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt).ToListAsync(cancellationToken);
        // A retired fermenter shows only while it has brews in view, unless every retired one is asked for (UI Design U9).
        fermenterRows = fermenterRows
            .Where(f => f.RetiredAt is null || includeRetired || fermenterIdsInRange.Contains(f.Id))
            .ToList();

        var unscheduled = await db.Brews.AsNoTracking()
            .Where(x => x.DeletedAt == null && x.FermenterId == null)
            .OrderBy(x => x.CreatedAt).ToListAsync(cancellationToken);

        var weeks = new List<CalendarWeek>();
        for (var week = from; week <= to; week = week.AddDays(7))
        {
            var (year, number) = IsoWeek.Of(week);
            weeks.Add(new CalendarWeek(week, year, number, week.ToString("yyyy-MM"), week == today));
        }

        var overlaps = BrewRules.OverlapGroups(brewRows.Select(b => (b.Id, b.Slot!.Value)))
            .Select(g => new CalendarOverlap(g.FermenterId, g.BrewIds, g.FromWeek, g.ToWeek)).ToList();

        var deadlines = new List<object>();
        foreach (var source in deadlineSources) deadlines.AddRange(await source.DeadlinesAsync(from, rangeEnd, cancellationToken));

        // The status of each linked Brewfather batch, from the saved copy, so a brew can say where its batch is up to.
        var batchIds = brewRows.Concat(unscheduled).Select(b => b.BfBatchId).Where(id => id != null).Distinct().ToList();
        var statuses = batchIds.Count == 0
            ? new Dictionary<string, string>()
            : await db.BfBatches.AsNoTracking().Where(x => batchIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Status, cancellationToken);
        BrewDto Dto(BrewRow b) =>
            BrewDto.From(b, today) with { BfBatchStatus = b.BfBatchId is { } id && statuses.TryGetValue(id, out var status) ? status : null };

        return new CalendarResponse(
            from, to, weeks,
            fermenterRows.Select(FermenterDto.From).ToList(),
            brewRows.Select(Dto).ToList(),
            overlaps,
            unscheduled.Select(Dto).ToList(),
            unscheduled.Count,
            new CalendarLayers(deadlines));
    }

    public async Task<IReadOnlyList<FermenterDto>> ListFermentersAsync(bool includeRetired, CancellationToken cancellationToken)
    {
        var rows = await db.Fermenters.AsNoTracking()
            .Where(x => includeRetired || x.RetiredAt == null)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt).ToListAsync(cancellationToken);
        return rows.Select(FermenterDto.From).ToList();
    }

    public async Task<FermenterDto> GetFermenterAsync(Guid id, CancellationToken cancellationToken) =>
        FermenterDto.From(await db.Fermenters.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw AppException.NotFound("There is no fermenter with that id."));

    public async Task<IReadOnlyList<BrewDto>> ListBrewsAsync(
        DateOnly? from, DateOnly? to, bool unscheduled, string? query, bool includeDeleted, CancellationToken cancellationToken)
    {
        var today = await support.CurrentMondayAsync(cancellationToken);
        var q = db.Brews.AsNoTracking().AsQueryable();
        if (!includeDeleted) q = q.Where(x => x.DeletedAt == null);
        if (unscheduled) q = q.Where(x => x.FermenterId == null);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var like = $"%{query.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
            q = q.Where(x => EF.Functions.ILike(x.Name, like));
        }
        var rows = await q.OrderBy(x => x.StartWeek).ThenBy(x => x.CreatedAt).ToListAsync(cancellationToken);
        if (from is not null || to is not null)
        {
            // Overlapping the range, so brews without a slot never match.
            rows = rows.Where(b => b.Slot is { } s
                && (to is null || s.StartWeek <= to) && (from is null || s.EndWeek > from)).ToList();
        }
        return rows.Select(b => BrewDto.From(b, today)).ToList();
    }

    public async Task<BrewDto> GetBrewAsync(Guid id, CancellationToken cancellationToken) =>
        BrewDto.From(await db.Brews.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw AppException.NotFound("There is no brew with that id."), await support.CurrentMondayAsync(cancellationToken));

    private static AppException Invalid(string field, string message) =>
        new("VALIDATION_FAILED", 400, "Validation failed", message, new Dictionary<string, string[]> { [field] = [message] });
}
