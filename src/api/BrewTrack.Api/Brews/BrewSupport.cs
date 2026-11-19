using System.Globalization;
using System.Text.Json;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Brews;

/// <summary>Lookups, the version check and the overlap warning, shared by the fermenter and brew handlers.</summary>
public sealed class BrewSupport(BrewTrackDb db, IClock clock)
{
    public async Task<DateOnly> CurrentMondayAsync(CancellationToken cancellationToken) =>
        LocalWeek.CurrentMonday(clock.UtcNow, await ZoneAsync(cancellationToken));

    /// <summary>Today's date in the configured time zone, for loans and anything else measured in days.</summary>
    public async Task<DateOnly> TodayAsync(CancellationToken cancellationToken) =>
        LocalWeek.Today(clock.UtcNow, await ZoneAsync(cancellationToken));

    private async Task<string?> ZoneAsync(CancellationToken cancellationToken)
    {
        var row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == "time.zone", cancellationToken);
        return row is null ? null : JsonSerializer.Deserialize<string>(row.Value);
    }

    public async Task<FermenterRow> RequireFermenterAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Fermenters.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
        ?? throw AppException.NotFound("There is no fermenter with that id.");

    /// <summary>A fermenter that can take new brews.</summary>
    public async Task<FermenterRow> RequireActiveFermenterAsync(Guid id, CancellationToken cancellationToken)
    {
        var fermenter = await RequireFermenterAsync(id, cancellationToken);
        if (fermenter.RetiredAt is not null)
        {
            throw AppException.Conflict("FERMENTER_RETIRED", "Fermenter is retired",
                $"{fermenter.Name} is retired and cannot take brews. Restore it first.");
        }
        return fermenter;
    }

    /// <summary>A brew that is not deleted. A deleted brew cannot be used here (API Outline, section 2.7).</summary>
    public async Task<BrewRow> RequireBrewAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Brews.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, cancellationToken)
        ?? throw AppException.NotFound("There is no brew with that id.");

    /// <summary>Rejects an edit made from a stale copy. The response carries the current row so the client can reload it.</summary>
    public static void CheckVersion(string supplied, uint current, string what, Func<object> currentRow)
    {
        if (supplied == current.ToString(CultureInfo.InvariantCulture)) return;
        throw AppException.Conflict("CONCURRENCY_CONFLICT", $"This {what} was changed elsewhere",
            "Reload and try again.", current: currentRow());
    }

    /// <summary>Raises one <c>BREW_OVERLAP</c> warning per other active brew whose slot overlaps this one (B5). Never blocks.</summary>
    public async Task WarnOverlapsAsync(CommandScope scope, BrewRow brew, CancellationToken cancellationToken)
    {
        if (brew.Slot is not { } slot || brew.DeletedAt is not null) return;

        var candidates = await db.Brews.AsNoTracking()
            .Where(x => x.DeletedAt == null && x.Id != brew.Id && x.FermenterId == slot.FermenterId && x.StartWeek != null)
            .ToListAsync(cancellationToken);
        var overlapping = candidates.Where(c => c.Slot is { } s && slot.Overlaps(s)).ToList();
        if (overlapping.Count == 0) return;

        var fermenterName = (await db.Fermenters.AsNoTracking().FirstAsync(x => x.Id == slot.FermenterId, cancellationToken)).Name;
        foreach (var other in overlapping)
        {
            var otherSlot = other.Slot!.Value;
            var firstShared = slot.StartWeek > otherSlot.StartWeek ? slot.StartWeek : otherSlot.StartWeek;
            scope.Warn(new Warning(
                "BREW_OVERLAP",
                $"{brew.Name} overlaps {other.Name} in {fermenterName} ({BrewRules.WeekLabel(firstShared)}).",
                "brew", brew.Id, [other.Id]));
        }
    }

    /// <summary>
    /// Sets the Brewfather batch and recipe a brew is linked to (Data Model, section 7.2). There is no foreign key, so the tag is
    /// checked against the cache here: it must be there, and a batch can belong to one live brew only. Blank means no link.
    /// </summary>
    public async Task ApplyTagsAsync(BrewRow row, string? batchId, string? recipeId, CancellationToken cancellationToken)
    {
        batchId = string.IsNullOrWhiteSpace(batchId) ? null : batchId.Trim();
        recipeId = string.IsNullOrWhiteSpace(recipeId) ? null : recipeId.Trim();

        if (batchId is not null && batchId != row.BfBatchId)
        {
            if (!await db.BfBatches.AnyAsync(b => b.Id == batchId, cancellationToken))
                throw AppException.Validation(new Dictionary<string, string[]> { ["bfBatchId"] = ["That batch is not in the Brewfather copy. Refresh from Brewfather first."] });
            var other = await db.Brews.AsNoTracking().FirstOrDefaultAsync(b => b.BfBatchId == batchId && b.DeletedAt == null && b.Id != row.Id, cancellationToken);
            if (other is not null)
            {
                throw AppException.Conflict("BATCH_ALREADY_LINKED", "That batch is already linked",
                    $"{other.Name} is already linked to that batch. A batch belongs to one brew.",
                    new Dictionary<string, string[]> { ["bfBatchId"] = [$"Already linked to {other.Name}."] });
            }
        }
        if (recipeId is not null && recipeId != row.BfRecipeId && !await db.BfRecipes.AnyAsync(r => r.Id == recipeId, cancellationToken))
        {
            throw AppException.Validation(new Dictionary<string, string[]> { ["bfRecipeId"] = ["That recipe is not in the Brewfather copy. Refresh from Brewfather first."] });
        }
        row.BfBatchId = batchId;
        row.BfRecipeId = recipeId;
    }

    public async Task<IReadOnlyList<(Guid Id, Slot Slot)>> ActiveSlotsAsync(Guid fermenterId, CancellationToken cancellationToken)
    {
        var rows = await db.Brews.AsNoTracking()
            .Where(x => x.DeletedAt == null && x.FermenterId == fermenterId && x.StartWeek != null)
            .ToListAsync(cancellationToken);
        return rows.Select(r => (r.Id, r.Slot!.Value)).ToList();
    }

    public async Task<bool> FermenterNameTakenAsync(string name, Guid? exceptId, CancellationToken cancellationToken)
    {
        var lower = name.Trim().ToLowerInvariant();
        return await db.Fermenters.AnyAsync(
            x => x.RetiredAt == null && x.Id != exceptId && x.Name.ToLower() == lower, cancellationToken);
    }

    public static AppException NameTaken(string name) =>
        AppException.Conflict("FERMENTER_NAME_TAKEN", "Name already used",
            $"There is already an active fermenter called {name}.",
            new Dictionary<string, string[]> { ["name"] = ["Already used by an active fermenter."] });
}
