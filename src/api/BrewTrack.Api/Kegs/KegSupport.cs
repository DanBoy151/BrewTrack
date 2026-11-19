using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Kegs;

/// <summary>Lookups, name checks and the fill warnings, shared by the keg, fill, loan and tap handlers.</summary>
public sealed class KegSupport(BrewTrackDb db)
{
    public async Task<KegRow> RequireKegAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Kegs.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
        ?? throw AppException.NotFound("There is no keg with that id.");

    /// <summary>A keg that can take new fills and loans.</summary>
    public async Task<KegRow> RequireActiveKegAsync(Guid id, CancellationToken cancellationToken)
    {
        var keg = await RequireKegAsync(id, cancellationToken);
        if (keg.RetiredAt is not null)
            throw AppException.Conflict("KEG_RETIRED", "Keg is retired", $"{keg.Name} is retired. Restore it first.");
        return keg;
    }

    public async Task<KegFillRow> RequireFillAsync(Guid id, CancellationToken cancellationToken) =>
        await db.KegFills.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
        ?? throw AppException.NotFound("There is no keg fill with that id.");

    public async Task<KegLoanRow> RequireLoanAsync(Guid id, CancellationToken cancellationToken) =>
        await db.KegLoans.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
        ?? throw AppException.NotFound("There is no keg loan with that id.");

    public async Task<bool> KegNameTakenAsync(string name, Guid? exceptId, CancellationToken cancellationToken)
    {
        var lower = name.Trim().ToLowerInvariant();
        return await db.Kegs.AnyAsync(x => x.RetiredAt == null && x.Id != exceptId && x.Name.ToLower() == lower, cancellationToken);
    }

    public static AppException NameTaken(string name) =>
        AppException.Conflict("KEG_NAME_TAKEN", "Name already used", $"There is already an active keg called {name}.",
            new Dictionary<string, string[]> { ["name"] = ["Already used by an active keg."] });

    /// <summary>The name and colour shown for fills: the brew when it exists and is live, otherwise the label.</summary>
    public async Task<Dictionary<Guid, (string Beer, string? Colour)>> BeersAsync(IEnumerable<KegFillRow> fills, CancellationToken cancellationToken)
    {
        var rows = fills.ToList();
        var brewIds = rows.Where(f => f.BrewId is not null).Select(f => f.BrewId!.Value).Distinct().ToList();
        var brews = await db.Brews.AsNoTracking().Where(b => brewIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, cancellationToken);
        return rows.ToDictionary(f => f.Id, f => Beer(f, f.BrewId is { } id && brews.TryGetValue(id, out var brew) ? brew : null));
    }

    public async Task<KegFillDto> FillDtoAsync(KegFillRow fill, CancellationToken cancellationToken)
    {
        var beer = (await BeersAsync([fill], cancellationToken))[fill.Id];
        return KegFillDto.From(fill, beer.Beer, beer.Colour);
    }

    private static (string Beer, string? Colour) Beer(KegFillRow fill, BrewRow? brew) =>
        brew is { DeletedAt: null } ? (brew.Name, brew.Colour) : (fill.Label ?? brew?.Name ?? "Unknown beer", brew?.Colour);

    /// <summary>
    /// The warnings for a saved fill (K4, K8): bigger than the keg, sharing weeks with another fill in the same keg, or the keg
    /// being out on loan. None of them blocks the save. Call after the fill has been saved so other new fills are visible too.
    /// </summary>
    public async Task WarnFillAsync(CommandScope scope, KegFillRow fill, KegRow keg, CancellationToken cancellationToken)
    {
        if (KegRules.ExceedsKeg(fill.VolumeL, keg.VolumeL))
        {
            scope.Warn(new Warning("FILL_EXCEEDS_KEG_VOLUME",
                $"{fill.VolumeL:0.##} L is more than {keg.Name} holds ({keg.VolumeL:0.##} L).", "keg_fill", fill.Id, [keg.Id]));
        }

        var others = await db.KegFills.AsNoTracking().Where(x => x.KegId == fill.KegId && x.Id != fill.Id).ToListAsync(cancellationToken);
        var span = KegRules.SpanOf(fill);
        var overlapping = others.Where(o => KegRules.SpanOf(o).Overlaps(span)).ToList();
        if (overlapping.Count > 0)
        {
            var beers = await BeersAsync(overlapping, cancellationToken);
            foreach (var other in overlapping)
            {
                var otherSpan = KegRules.SpanOf(other);
                var first = otherSpan.FilledWeek > span.FilledWeek ? otherSpan.FilledWeek : span.FilledWeek;
                scope.Warn(new Warning("KEG_FILL_OVERLAP",
                    $"{keg.Name} already has {beers[other.Id].Beer} in {BrewRules.WeekLabel(first)}.", "keg_fill", fill.Id, [other.Id]));
            }
        }

        if (await db.KegLoans.AnyAsync(x => x.KegId == keg.Id && x.ReturnedOn == null, cancellationToken))
        {
            scope.Warn(new Warning("KEG_ON_LOAN", $"{keg.Name} is out on loan.", "keg", keg.Id, null));
        }
    }
}
