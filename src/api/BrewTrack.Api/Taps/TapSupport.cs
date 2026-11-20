using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Kegs;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Rows;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Taps;

/// <summary>Lookups, name checks, the queue helpers and dto building, shared by the tap handlers and the reader.</summary>
public sealed class TapSupport(BrewTrackDb db, BrewSupport brews)
{
    public async Task<TapRow> RequireTapAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Taps.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
        ?? throw AppException.NotFound("There is no tap with that id.");

    public async Task<TapRow> RequireActiveTapAsync(Guid id, CancellationToken cancellationToken)
    {
        var tap = await RequireTapAsync(id, cancellationToken);
        if (tap.RetiredAt is not null) throw AppException.Conflict("TAP_RETIRED", "Tap is retired", $"{tap.Name} is retired. Restore it first.");
        return tap;
    }

    /// <summary>A tap is identified by its name together with its location: two locations may each have a "Tap 1".</summary>
    public async Task<bool> TapNameTakenAsync(string name, Guid locationId, Guid? exceptId, CancellationToken cancellationToken)
    {
        var lower = name.Trim().ToLowerInvariant();
        return await db.Taps.AnyAsync(
            x => x.RetiredAt == null && x.Id != exceptId && x.LocationId == locationId && x.Name.ToLower() == lower, cancellationToken);
    }

    public static AppException TapNameTaken(string name) =>
        AppException.Conflict("TAP_NAME_TAKEN", "Name already used", $"There is already an active tap called {name} in that location.",
            new Dictionary<string, string[]> { ["name"] = ["Already used by an active tap in this location."] });

    public async Task<TapLocationRow> RequireActiveLocationAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await db.TapLocations.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw AppException.NotFound("There is no tap location with that id.");
        if (row.RetiredAt is not null) throw AppException.Conflict("LOCATION_RETIRED", "Location is retired", $"{row.Name} is retired.");
        return row;
    }

    public async Task<TapTypeRow> RequireActiveTypeAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await db.TapTypes.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw AppException.NotFound("There is no tap type with that id.");
        if (row.RetiredAt is not null) throw AppException.Conflict("TYPE_RETIRED", "Type is retired", $"{row.Name} is retired.");
        return row;
    }

    public async Task<TapDto> TapDtoAsync(TapRow tap, CancellationToken cancellationToken)
    {
        var location = await db.TapLocations.AsNoTracking().FirstAsync(x => x.Id == tap.LocationId, cancellationToken);
        var type = await db.TapTypes.AsNoTracking().FirstAsync(x => x.Id == tap.TypeId, cancellationToken);
        return TapDto.From(tap, location.Name, type.Name);
    }

    public async Task<AssignmentDto?> OpenAssignmentDtoAsync(Guid tapId, CancellationToken cancellationToken)
    {
        var row = await db.TapAssignments.AsNoTracking().FirstOrDefaultAsync(x => x.TapId == tapId && x.ToAt == null, cancellationToken);
        return row is null ? null : AssignmentDto.From(row);
    }

    /// <summary>The queue items of one or more taps, in order, with the brew's name, colour and state.</summary>
    public async Task<List<QueueItemDto>> QueueDtosAsync(IReadOnlyCollection<TapQueueItemRow> items, CancellationToken cancellationToken)
    {
        var brewIds = items.Select(i => i.BrewId).Distinct().ToList();
        var brewRows = await db.Brews.AsNoTracking().Where(b => brewIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, cancellationToken);
        var monday = await brews.CurrentMondayAsync(cancellationToken);
        return items.OrderBy(i => i.SortOrder).Select(i =>
        {
            var brew = brewRows[i.BrewId];
            return new QueueItemDto(i.Id, i.TapId, i.BrewId, brew.Name, brew.Colour, i.IndicativeDate, i.KegFillId, i.SortOrder,
                TapRules.BrewState(brew.Slot, monday), i.Notes, i.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }).ToList();
    }

    public async Task<QueueItemDto> QueueDtoAsync(TapQueueItemRow item, CancellationToken cancellationToken) =>
        (await QueueDtosAsync([item], cancellationToken))[0];

    /// <summary>Renumbers a tap's queue 1, 2, 3, … in the given order, auditing each item whose position changed.</summary>
    public async Task RenumberQueueAsync(CommandScope scope, Guid tapId, IReadOnlyList<Guid> orderedIds, CancellationToken cancellationToken)
    {
        var items = await db.TapQueueItems.Where(x => x.TapId == tapId).ToDictionaryAsync(x => x.Id, cancellationToken);
        for (var i = 0; i < orderedIds.Count; i++)
        {
            var item = items[orderedIds[i]];
            if (item.SortOrder == i + 1) continue;
            var before = RowMapper<TapQueueItemRow>.ToJson(item);
            item.SortOrder = i + 1;
            scope.Record("tap_queue_item", item.Id, AuditActions.Update, before, RowMapper<TapQueueItemRow>.ToJson(item));
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Removes queue items, one audit row each. Used when a tap is retired and when a queued brew is deleted.</summary>
    public async Task RemoveQueueItemsAsync(CommandScope scope, IEnumerable<TapQueueItemRow> items, CancellationToken cancellationToken)
    {
        foreach (var item in items.ToList())
        {
            scope.Record("tap_queue_item", item.Id, AuditActions.Delete, RowMapper<TapQueueItemRow>.ToJson(item), null);
            db.TapQueueItems.Remove(item);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The fill must belong to the queued brew (API Outline, section 7.4).</summary>
    public async Task CheckFillMatchesBrewAsync(Guid? fillId, Guid brewId, CancellationToken cancellationToken)
    {
        if (fillId is not { } id) return;
        var fill = await db.KegFills.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw AppException.NotFound("There is no keg fill with that id.");
        if (fill.BrewId != brewId) throw KegValidation.Invalid("kegFillId", "That fill is not of the queued brew.");
    }
}
