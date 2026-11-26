using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Kegs;

/// <summary>The read side of the kegs module: the keg grid read model and the plain lists (API Outline, section 6).</summary>
public sealed class KegReader(BrewTrackDb db, BrewSupport brews, KegSupport support)
{
    public async Task<KegGridResponse> GetGridAsync(DateOnly from, int? weekCount, bool includeRetired, CancellationToken cancellationToken)
    {
        if (!IsoWeek.IsMonday(from))
        {
            throw new AppException("NOT_A_MONDAY", 400, "Weeks start on a Monday", "from must be a Monday.",
                new Dictionary<string, string[]> { ["from"] = ["Must be a Monday."] });
        }
        var count = weekCount ?? KegRules.DefaultGridWeeks;
        if (count < 1 || count > KegRules.MaxGridWeeks) throw KegValidation.Invalid("weeks", $"Must be between 1 and {KegRules.MaxGridWeeks}.");

        var today = await brews.TodayAsync(cancellationToken);
        var monday = IsoWeek.MondayOf(today);
        var weekStarts = Enumerable.Range(0, count).Select(i => from.AddDays(7 * i)).ToList();
        var last = weekStarts[^1];
        var weeks = weekStarts.Select(w =>
        {
            var (year, number) = IsoWeek.Of(w);
            return new GridWeek(w, year, number, w == monday);
        }).ToList();

        var kegs = await db.Kegs.AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt).ToListAsync(cancellationToken);
        // Fills up to the later of the window's end and this week, so each row can also report what is in the keg now.
        var horizon = last > monday ? last : monday;
        var fillRows = await db.KegFills.AsNoTracking().Where(x => x.FilledWeek <= horizon).ToListAsync(cancellationToken);
        var beers = await support.BeersAsync(fillRows, cancellationToken);
        var loans = await db.KegLoans.AsNoTracking().Where(x => x.ReturnedOn == null).ToDictionaryAsync(x => x.KegId, cancellationToken);
        var onTap = await OnTapByKegAsync(cancellationToken);

        var rows = new List<GridRowDto>();
        foreach (var keg in kegs)
        {
            var mine = fillRows.Where(f => f.KegId == keg.Id).ToList();
            var cells = KegRules.Cells(mine.Select(KegRules.SpanOf).ToList(), weekStarts);
            // A retired keg shows only while something is in it during the weeks in view, unless every retired keg is asked for.
            if (keg.RetiredAt is not null && !includeRetired && cells.All(c => c.State == CellState.Empty)) continue;

            var cellDtos = cells.Select(c => new GridCellDto(
                c.WeekStart, c.State switch { CellState.NewlyFilled => "newlyFilled", CellState.Occupied => "occupied", _ => "empty" },
                c.FillId, c.FillId is { } id ? beers[id].Beer : null, c.FillId is { } id2 ? beers[id2].Colour : null, c.Overlap)).ToList();
            loans.TryGetValue(keg.Id, out var loan);
            onTap.TryGetValue(keg.Id, out var tap);
            // What is in the keg now: the live (not emptied) fill covering this week, the most recent if two do.
            var current = mine.Where(f => f.Status != FillStatus.Emptied && KegRules.SpanOf(f).Covers(monday))
                .OrderByDescending(f => f.FilledWeek).ThenByDescending(f => f.CreatedAt).FirstOrDefault();
            rows.Add(new GridRowDto(
                KegDto.From(keg),
                loan is null ? null : new GridLoanDto(loan.Id, loan.Borrower, loan.DateOut, loan.ExpectedReturn,
                    KegRules.IsOverdue(loan.ExpectedReturn, loan.ReturnedOn, today)),
                tap,
                current is null ? null : new GridCurrentDto(current.Id, beers[current.Id].Beer, beers[current.Id].Colour, current.FilledWeek),
                cellDtos));
        }
        return new KegGridResponse(from, weeks, rows);
    }

    public async Task<IReadOnlyList<KegDto>> ListKegsAsync(bool includeRetired, CancellationToken cancellationToken)
    {
        var rows = await db.Kegs.AsNoTracking().Where(x => includeRetired || x.RetiredAt == null)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt).ToListAsync(cancellationToken);
        return rows.Select(KegDto.From).ToList();
    }

    public async Task<KegDetailDto> GetKegAsync(Guid id, CancellationToken cancellationToken)
    {
        var keg = await db.Kegs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw AppException.NotFound("There is no keg with that id.");
        var today = await brews.TodayAsync(cancellationToken);
        var monday = IsoWeek.MondayOf(today);

        // The current fill is the live (not emptied) fill that covers this week, else the latest live one.
        var live = await db.KegFills.AsNoTracking().Where(x => x.KegId == id && x.Status != FillStatus.Emptied).ToListAsync(cancellationToken);
        var current = live.Where(f => KegRules.SpanOf(f).Covers(monday)).OrderByDescending(f => f.FilledWeek).FirstOrDefault()
            ?? live.OrderByDescending(f => f.FilledWeek).FirstOrDefault();
        var loan = await db.KegLoans.AsNoTracking().FirstOrDefaultAsync(x => x.KegId == id && x.ReturnedOn == null, cancellationToken);
        (await OnTapByKegAsync(cancellationToken)).TryGetValue(id, out var tap);
        return new KegDetailDto(
            KegDto.From(keg),
            current is null ? null : await support.FillDtoAsync(current, cancellationToken),
            loan is null ? null : KegLoanDto.From(loan, keg.Name, today),
            tap);
    }

    public async Task<IReadOnlyList<KegFillDto>> ListFillsAsync(
        Guid? kegId, Guid? brewId, string? status, DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        if (status is not null && !FillStatus.IsValid(status)) throw KegValidation.Invalid("status", "Must be planned, filled or emptied.");
        var q = db.KegFills.AsNoTracking().AsQueryable();
        if (kegId is not null) q = q.Where(x => x.KegId == kegId);
        if (brewId is not null) q = q.Where(x => x.BrewId == brewId);
        if (status is not null) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.FilledWeek).ThenByDescending(x => x.CreatedAt).ToListAsync(cancellationToken);
        if (from is not null || to is not null)
        {
            // Overlapping the range: the fill starts by `to` and has not ended before `from`.
            rows = rows.Where(f => (to is null || f.FilledWeek <= to) && (from is null || KegRules.SpanOf(f).LastWeek is not { } l || l >= from)).ToList();
        }
        var beers = await support.BeersAsync(rows, cancellationToken);
        return rows.Select(f => KegFillDto.From(f, beers[f.Id].Beer, beers[f.Id].Colour)).ToList();
    }

    public async Task<KegFillDto> GetFillAsync(Guid id, CancellationToken cancellationToken) =>
        await support.FillDtoAsync(
            await db.KegFills.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw AppException.NotFound("There is no keg fill with that id."), cancellationToken);

    public async Task<IReadOnlyList<KegLoanDto>> ListLoansAsync(bool? open, bool? overdue, Guid? kegId, CancellationToken cancellationToken)
    {
        var today = await brews.TodayAsync(cancellationToken);
        var q = db.KegLoans.AsNoTracking().AsQueryable();
        if (kegId is not null) q = q.Where(x => x.KegId == kegId);
        if (open == true) q = q.Where(x => x.ReturnedOn == null);
        if (overdue == true) q = q.Where(x => x.ReturnedOn == null && x.ExpectedReturn < today);
        var rows = await q.OrderByDescending(x => x.DateOut).ThenByDescending(x => x.CreatedAt).ToListAsync(cancellationToken);
        var names = await db.Kegs.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        return rows.Select(l => KegLoanDto.From(l, names[l.KegId], today)).ToList();
    }

    /// <summary>
    /// Fills that are in a keg now and expected to run out by the end of the window (the dashboard's "empty soon"). A fill whose
    /// expected week has already passed but is not marked emptied is still listed, since the keg is not free.
    /// </summary>
    public async Task<IReadOnlyList<EmptySoonDto>> EmptySoonAsync(int withinWeeks, CancellationToken cancellationToken)
    {
        var monday = IsoWeek.MondayOf(await brews.TodayAsync(cancellationToken));
        var fills = await db.KegFills.AsNoTracking().Where(x => x.Status == FillStatus.Filled && x.FilledWeek <= monday).ToListAsync(cancellationToken);
        var due = KegRules.EmptySoon(fills.Select(KegRules.SpanOf).ToList(), monday, withinWeeks).ToHashSet();
        var chosen = fills.Where(f => due.Contains(KegRules.SpanOf(f).Id)).ToList();
        var kegs = await db.Kegs.AsNoTracking().ToDictionaryAsync(x => x.Id, cancellationToken);
        var beers = await support.BeersAsync(chosen, cancellationToken);
        var onTap = await OnTapByKegAsync(cancellationToken);
        return chosen
            .Select(f => (Fill: f, Last: KegRules.SpanOf(f).LastWeek!.Value))
            .OrderBy(x => x.Last).ThenBy(x => kegs[x.Fill.KegId].Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => new EmptySoonDto(
                KegFillDto.From(x.Fill, beers[x.Fill.Id].Beer, beers[x.Fill.Id].Colour), kegs[x.Fill.KegId].Name, x.Last, x.Last < monday,
                onTap.GetValueOrDefault(x.Fill.KegId)))
            .ToList();
    }

    private async Task<Dictionary<Guid, OnTapDto>> OnTapByKegAsync(CancellationToken cancellationToken)
    {
        var rows = await (from a in db.TapAssignments.AsNoTracking()
                          join f in db.KegFills.AsNoTracking() on a.KegFillId equals f.Id
                          join t in db.Taps.AsNoTracking() on a.TapId equals t.Id
                          where a.ToAt == null
                          select new { f.KegId, t.Id, t.Name, FillId = f.Id }).ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.KegId).ToDictionary(g => g.Key, g => new OnTapDto(g.First().Id, g.First().Name, g.First().FillId));
    }
}
