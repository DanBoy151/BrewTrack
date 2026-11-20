using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Settings;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Competitions;

/// <summary>The read side of competitions: lists, the medal tally, Brewer of the Year and the calendar's deadline markers (API Outline, section 11b).</summary>
public sealed class CompetitionReader(BrewTrackDb db, CompetitionSupport support, SettingsService settings, BrewSupport brews) : IDeadlineLayerSource
{
    public async Task<IReadOnlyList<CompetitionDto>> ListAsync(bool includeRetired, int? year, CancellationToken cancellationToken)
    {
        var rows = await db.Competitions.AsNoTracking().Where(x => includeRetired || x.RetiredAt == null).ToListAsync(cancellationToken);
        if (year is { } y) rows = rows.Where(r => CompetitionRules.SeasonYear(r) == y).ToList();
        var counts = await EntryCountsAsync(cancellationToken);
        var (condition, brew) = await support.LeadsAsync(cancellationToken);
        return rows
            .OrderByDescending(CompetitionRules.SeasonYear)
            .ThenBy(r => r.JudgingDate ?? r.ShippingDeadline ?? r.EntryDeadline ?? DateOnly.MaxValue)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r => CompetitionDto.From(r, CompetitionRules.ResolveChain(r, condition, brew), counts.GetValueOrDefault(r.Id)))
            .ToList();
    }

    public async Task<CompetitionDto> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await db.Competitions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw AppException.NotFound("There is no competition with that id.");
        return await support.DtoAsync(row, cancellationToken);
    }

    public async Task<IReadOnlyList<EntryDto>> ListEntriesAsync(Guid? competitionId, Guid? brewId, bool includeRetired, CancellationToken cancellationToken)
    {
        var query = db.CompetitionEntries.AsNoTracking().Where(x => includeRetired || x.RetiredAt == null);
        if (competitionId is { } c) query = query.Where(x => x.CompetitionId == c);
        if (brewId is { } b) query = query.Where(x => x.BrewId == b);
        var rows = await query.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        return await support.EntryDtosAsync(rows, cancellationToken);
    }

    public async Task<EntryDto> GetEntryAsync(Guid id, CancellationToken cancellationToken) =>
        await support.EntryDtoAsync(
            await db.CompetitionEntries.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw AppException.NotFound("There is no entry with that id."), cancellationToken);

    /// <summary>
    /// The medal tally, filtered by season and/or competition (C11); no filter means all time. Withdrawn entries do not count, and a
    /// placing counts the same as a medal. Archived competitions still count, since the medals were won.
    /// </summary>
    public async Task<MedalTallyDto> MedalsAsync(int? year, Guid? competitionId, CancellationToken cancellationToken)
    {
        var competitions = await db.Competitions.AsNoTracking().ToListAsync(cancellationToken);
        var entries = await db.CompetitionEntries.AsNoTracking().Where(x => x.RetiredAt == null && x.Medal != null).ToListAsync(cancellationToken);

        var rows = competitions
            .Where(c => (year is null || CompetitionRules.SeasonYear(c) == year) && (competitionId is null || c.Id == competitionId))
            .Select(c => new { Competition = c, Counts = CompetitionRules.Count(entries.Where(e => e.CompetitionId == c.Id).Select(e => e.Medal)) })
            .Where(x => x.Counts.Gold + x.Counts.Silver + x.Counts.Bronze > 0)
            .OrderByDescending(x => CompetitionRules.SeasonYear(x.Competition))
            .ThenBy(x => x.Competition.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => new MedalRow(x.Competition.Id, x.Competition.Name, CompetitionRules.SeasonYear(x.Competition),
                x.Competition.CountsTowardBoty, new MedalCounts(x.Counts.Gold, x.Counts.Silver, x.Counts.Bronze)))
            .ToList();

        var totals = new MedalCounts(rows.Sum(r => r.Medals.Gold), rows.Sum(r => r.Medals.Silver), rows.Sum(r => r.Medals.Bronze));
        return new MedalTallyDto(year, competitionId, totals, rows, Years(competitions));
    }

    /// <summary>Brewer of the Year for a season (C2, C10): only competitions that count, points by medal from the setting.</summary>
    public async Task<BotyDto> BotyAsync(int? year, CancellationToken cancellationToken)
    {
        var season = year ?? (await brews.TodayAsync(cancellationToken)).Year;
        var points = await settings.GetBotyPointsAsync(cancellationToken);
        var competitions = await db.Competitions.AsNoTracking().ToListAsync(cancellationToken);
        var counting = competitions.Where(c => c.CountsTowardBoty && CompetitionRules.SeasonYear(c) == season).ToDictionary(c => c.Id);

        var ids = counting.Keys.ToList();
        var entries = await db.CompetitionEntries.AsNoTracking()
            .Where(e => e.RetiredAt == null && ids.Contains(e.CompetitionId)).ToListAsync(cancellationToken);
        var brewNames = await db.Brews.AsNoTracking().Where(b => entries.Select(e => e.BrewId).Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Name, cancellationToken);

        var medalled = entries.Where(e => Medals.IsValid(e.Medal))
            .OrderBy(e => counting[e.CompetitionId].Name, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.CreatedAt)
            .Select(e => new BotyEntryDto(e.Id, e.CompetitionId, counting[e.CompetitionId].Name, brewNames.GetValueOrDefault(e.BrewId, "Unknown beer"),
                e.Category, e.Medal!, points.For(e.Medal)))
            .ToList();

        var (gold, silver, bronze) = CompetitionRules.Count(medalled.Select(e => e.Medal));
        return new BotyDto(
            season, points, medalled.Sum(e => e.Points), new MedalCounts(gold, silver, bronze),
            entries.Select(e => e.CompetitionId).Distinct().Count(), medalled, Years(competitions, season));
    }

    /// <summary>Deadline markers for the weeks in view (<c>layers.deadlines</c>): brew by, condition by, shipping and entry deadlines of active competitions.</summary>
    public async Task<IReadOnlyList<object>> DeadlinesAsync(DateOnly from, DateOnly toExclusive, CancellationToken cancellationToken) =>
        (await MarkersAsync(from, toExclusive, cancellationToken)).Cast<object>().ToList();

    /// <summary>The same markers, typed, for the dashboard.</summary>
    public async Task<IReadOnlyList<DeadlineMarker>> MarkersAsync(DateOnly from, DateOnly toExclusive, CancellationToken cancellationToken)
    {
        var rows = await db.Competitions.AsNoTracking().Where(x => x.RetiredAt == null).ToListAsync(cancellationToken);
        var (condition, brew) = await support.LeadsAsync(cancellationToken);
        var markers = new List<DeadlineMarker>();
        foreach (var row in rows)
        {
            var chain = CompetitionRules.ResolveChain(row, condition, brew);
            Add(markers, row, NotificationKinds.BrewBy, chain.BrewBy, "Brew by", chain.BrewByIsManual, from, toExclusive);
            Add(markers, row, NotificationKinds.ConditionBy, chain.ConditionBy, "Condition by", chain.ConditionByIsManual, from, toExclusive);
            Add(markers, row, NotificationKinds.ShippingDeadline, row.ShippingDeadline, "Ship by", false, from, toExclusive);
            Add(markers, row, NotificationKinds.EntryDeadline, row.EntryDeadline, "Entries close", false, from, toExclusive);
        }
        return markers.OrderBy(m => m.Date).ThenBy(m => m.CompetitionName, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Kind).ToList();
    }

    private static void Add(
        List<DeadlineMarker> markers, CompetitionRow row, string kind, DateOnly? date, string label, bool isManual, DateOnly from, DateOnly toExclusive)
    {
        if (date is not { } d || d < from || d >= toExclusive) return;
        markers.Add(new DeadlineMarker(kind, d, CompetitionRules.WeekOf(d), row.Id, row.Name, $"{label}: {row.Name}", isManual));
    }

    private async Task<Dictionary<Guid, int>> EntryCountsAsync(CancellationToken cancellationToken) =>
        await db.CompetitionEntries.AsNoTracking().Where(x => x.RetiredAt == null)
            .GroupBy(x => x.CompetitionId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

    /// <summary>The seasons that have a competition, newest first, so the year switch has something to show. The shown season is always included.</summary>
    private static IReadOnlyList<int> Years(IEnumerable<CompetitionRow> competitions, int? include = null) =>
        competitions.Select(CompetitionRules.SeasonYear).Concat(include is { } y ? [y] : []).Distinct().OrderDescending().ToList();
}
