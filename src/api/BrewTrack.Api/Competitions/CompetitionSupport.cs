using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Settings;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Competitions;

/// <summary>Lookups, the deadline chain settings and the DTO builders, shared by the competition handlers and the reader.</summary>
public sealed class CompetitionSupport(BrewTrackDb db, SettingsService settings)
{
    public async Task<CompetitionRow> RequireCompetitionAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Competitions.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
        ?? throw AppException.NotFound("There is no competition with that id.");

    /// <summary>A competition that can take new entries.</summary>
    public async Task<CompetitionRow> RequireActiveCompetitionAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await RequireCompetitionAsync(id, cancellationToken);
        if (row.RetiredAt is not null)
            throw AppException.Conflict("COMPETITION_RETIRED", "Competition is archived", $"{row.Name} is archived. Restore it first.");
        return row;
    }

    public async Task<CompetitionEntryRow> RequireEntryAsync(Guid id, CancellationToken cancellationToken) =>
        await db.CompetitionEntries.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
        ?? throw AppException.NotFound("There is no entry with that id.");

    public async Task<ScoresheetLinkRow> RequireScoresheetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.ScoresheetLinks.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
        ?? throw AppException.NotFound("There is no scoresheet link with that id.");

    /// <summary>The lead weeks for condition-by and brew-by, from the settings (V6).</summary>
    public async Task<(int Condition, int Brew)> LeadsAsync(CancellationToken cancellationToken) =>
        (await settings.GetIntAsync("competition.condition_lead_weeks", cancellationToken),
         await settings.GetIntAsync("competition.brew_lead_weeks", cancellationToken));

    public async Task<ResolvedChain> ChainAsync(CompetitionRow row, CancellationToken cancellationToken)
    {
        var (condition, brew) = await LeadsAsync(cancellationToken);
        return CompetitionRules.ResolveChain(row, condition, brew);
    }

    /// <summary>Rejects an edit made from a stale copy. The current row is built only when it is needed for the answer.</summary>
    public async Task CheckCompetitionVersionAsync(string supplied, CompetitionRow row, CancellationToken cancellationToken)
    {
        if (supplied == row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)) return;
        var current = await DtoAsync(row, cancellationToken);
        BrewSupport.CheckVersion(supplied, row.Version, "competition", () => current);
    }

    public async Task CheckEntryVersionAsync(string supplied, CompetitionEntryRow row, CancellationToken cancellationToken)
    {
        if (supplied == row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)) return;
        var current = await EntryDtoAsync(row, cancellationToken);
        BrewSupport.CheckVersion(supplied, row.Version, "competition entry", () => current);
    }

    public async Task<CompetitionDto> DtoAsync(CompetitionRow row, CancellationToken cancellationToken)
    {
        var count = await db.CompetitionEntries.CountAsync(x => x.CompetitionId == row.Id && x.RetiredAt == null, cancellationToken);
        return CompetitionDto.From(row, await ChainAsync(row, cancellationToken), count);
    }

    public async Task<EntryDto> EntryDtoAsync(CompetitionEntryRow row, CancellationToken cancellationToken) =>
        (await EntryDtosAsync([row], cancellationToken))[0];

    public async Task<IReadOnlyList<EntryDto>> EntryDtosAsync(IReadOnlyList<CompetitionEntryRow> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0) return [];
        var competitionIds = rows.Select(r => r.CompetitionId).Distinct().ToList();
        var brewIds = rows.Select(r => r.BrewId).Distinct().ToList();
        var entryIds = rows.Select(r => r.Id).ToList();
        var competitions = await db.Competitions.AsNoTracking().Where(c => competitionIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken);
        var brews = await db.Brews.AsNoTracking().Where(b => brewIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, cancellationToken);
        var sheets = (await db.ScoresheetLinks.AsNoTracking().Where(s => entryIds.Contains(s.EntryId)).OrderBy(s => s.CreatedAt).ThenBy(s => s.Id).ToListAsync(cancellationToken))
            .GroupBy(s => s.EntryId).ToDictionary(g => g.Key, g => (IReadOnlyList<ScoresheetDto>)g.Select(ScoresheetDto.From).ToList());
        var points = await settings.GetBotyPointsAsync(cancellationToken);

        return rows.Select(r =>
        {
            var competition = competitions[r.CompetitionId];
            brews.TryGetValue(r.BrewId, out var brew);
            return new EntryDto(
                r.Id, r.CompetitionId, competition.Name, CompetitionRules.SeasonYear(competition), competition.CountsTowardBoty,
                r.BrewId, brew?.Name ?? "Unknown beer", brew?.Colour, r.Category, r.Style, r.Status, r.Medal, r.Placing, r.Score, r.ResultNotes, r.Notes,
                competition.CountsTowardBoty ? points.For(r.Medal) : 0,
                sheets.TryGetValue(r.Id, out var list) ? list : [], r.RetiredAt, r.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }).ToList();
    }
}
