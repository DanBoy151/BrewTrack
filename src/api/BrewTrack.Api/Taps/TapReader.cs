using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Kegs;
using BrewTrack.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Taps;

/// <summary>The read side of the taps module: the tap board read model and the plain lists (API Outline, section 7).</summary>
public sealed class TapReader(BrewTrackDb db, TapSupport support, KegSupport kegSupport)
{
    public async Task<TapBoardResponse> GetBoardAsync(bool includeRetired, CancellationToken ct)
    {
        var locations = await db.TapLocations.AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt).ToListAsync(ct);
        var types = await db.TapTypes.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var taps = await db.Taps.AsNoTracking().Where(x => includeRetired || x.RetiredAt == null)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt).ToListAsync(ct);
        var tapIds = taps.Select(t => t.Id).ToList();

        var open = await db.TapAssignments.AsNoTracking().Where(a => a.ToAt == null && tapIds.Contains(a.TapId)).ToListAsync(ct);
        var fills = await db.KegFills.AsNoTracking().Where(f => open.Select(a => a.KegFillId).Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);
        var kegs = await db.Kegs.AsNoTracking().ToDictionaryAsync(k => k.Id, ct);
        var beers = await kegSupport.BeersAsync(fills.Values, ct);
        var brewIds = fills.Values.Where(f => f.BrewId is not null).Select(f => f.BrewId!.Value).ToList();
        var brewRows = await db.Brews.AsNoTracking().Where(b => brewIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);
        var queueItems = await db.TapQueueItems.AsNoTracking().Where(q => tapIds.Contains(q.TapId)).ToListAsync(ct);
        var queueDtos = (await support.QueueDtosAsync(queueItems, ct)).GroupBy(q => q.TapId).ToDictionary(g => g.Key, g => g.ToList());

        var result = new List<BoardLocation>();
        foreach (var location in locations)
        {
            var mine = taps.Where(t => t.LocationId == location.Id).ToList();
            if (location.RetiredAt is not null && mine.Count == 0) continue;   // a retired location shows only while taps still use it

            var boardTaps = mine.Select(t =>
            {
                var assignment = open.FirstOrDefault(a => a.TapId == t.Id);
                BoardCurrent? current = null;
                if (assignment is not null)
                {
                    var fill = fills[assignment.KegFillId];
                    var keg = kegs[fill.KegId];
                    var brew = fill.BrewId is { } id && brewRows.TryGetValue(id, out var b) && b.DeletedAt is null ? b : null;
                    current = new BoardCurrent(
                        assignment.Id, assignment.FromAt, new BoardFill(fill.Id, keg.Id, keg.Name, fill.VolumeL),
                        new BoardBeer(brew?.Id, beers[fill.Id].Beer, brew?.Style, beers[fill.Id].Colour),
                        null);   // Needs the KegKing adapter (phase 2).
                }
                return new BoardTap(
                    new BoardTapInfo(t.Id, t.Name, t.TypeId, types[t.TypeId], t.Notes, t.RetiredAt,
                        t.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    current, queueDtos.GetValueOrDefault(t.Id) ?? []);
            }).ToList();
            result.Add(new BoardLocation(location.Id, location.Name, location.Colour, location.RetiredAt, boardTaps));
        }
        return new TapBoardResponse(result);
    }

    public async Task<IReadOnlyList<LookupDto>> ListLookupsAsync(string kind, bool includeRetired, CancellationToken ct)
    {
        IEnumerable<LookupRow> rows = kind == LookupKinds.Location
            ? await db.TapLocations.AsNoTracking().Where(x => includeRetired || x.RetiredAt == null).OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt).ToListAsync(ct)
            : await db.TapTypes.AsNoTracking().Where(x => includeRetired || x.RetiredAt == null).OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt).ToListAsync(ct);
        return rows.Select(LookupDto.From).ToList();
    }

    public async Task<IReadOnlyList<TapDto>> ListTapsAsync(bool includeRetired, Guid? locationId, CancellationToken ct)
    {
        var q = db.Taps.AsNoTracking().Where(x => includeRetired || x.RetiredAt == null);
        if (locationId is not null) q = q.Where(x => x.LocationId == locationId);
        var rows = await q.OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt).ToListAsync(ct);
        var locations = await db.TapLocations.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var types = await db.TapTypes.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        return rows.Select(t => TapDto.From(t, locations[t.LocationId], types[t.TypeId])).ToList();
    }

    public async Task<IReadOnlyList<AssignmentHistoryDto>> GetHistoryAsync(Guid tapId, CancellationToken ct)
    {
        await support.RequireTapAsync(tapId, ct);
        var rows = await db.TapAssignments.AsNoTracking().Where(x => x.TapId == tapId).OrderByDescending(x => x.FromAt).ToListAsync(ct);
        var fillIds = rows.Select(r => r.KegFillId).ToList();
        var fills = await db.KegFills.AsNoTracking().Where(f => fillIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);
        var kegs = await db.Kegs.AsNoTracking().ToDictionaryAsync(k => k.Id, k => k.Name, ct);
        var beers = await kegSupport.BeersAsync(fills.Values, ct);
        return rows.Select(r =>
        {
            var fill = fills[r.KegFillId];
            return new AssignmentHistoryDto(r.Id, fill.Id, fill.KegId, kegs[fill.KegId], beers[fill.Id].Beer, beers[fill.Id].Colour, r.FromAt, r.ToAt);
        }).ToList();
    }

    public async Task<IReadOnlyList<QueueItemDto>> GetQueueAsync(Guid tapId, CancellationToken ct)
    {
        await support.RequireTapAsync(tapId, ct);
        return await support.QueueDtosAsync(await db.TapQueueItems.AsNoTracking().Where(x => x.TapId == tapId).ToListAsync(ct), ct);
    }
}
