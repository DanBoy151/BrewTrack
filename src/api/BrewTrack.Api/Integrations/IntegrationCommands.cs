using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Rows;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Integrations;

public sealed record SetOverrideCommand(string EntityType, string EntityId, string Field, string Value) : ICommand<OverrideDto>;

/// <summary>"Keep my value" for an override that has drifted: the user's value stays, Brewfather's new value becomes the baseline.</summary>
public sealed record KeepOverrideCommand(Guid Id, string Version) : ICommand<OverrideDto>;

/// <summary>Removes an override, so the field reads as Brewfather says. For a drifted override this is "accept the new value".</summary>
public sealed record ClearOverrideCommand(Guid Id, string Version) : ICommand<OverrideDto>;

/// <summary>Makes a brew from a cached batch, or returns the brew already linked to it (V14).</summary>
public sealed record CreateBrewFromBatchCommand(string BatchId) : ICommand<BrewDto>;

public sealed class IntegrationValidators :
    IValidator<SetOverrideCommand>, IValidator<KeepOverrideCommand>, IValidator<ClearOverrideCommand>
{
    public IReadOnlyDictionary<string, string[]> Validate(SetOverrideCommand c)
    {
        var errors = new Dictionary<string, string[]>();
        if (!OverrideTargets.Fields.ContainsKey(c.EntityType ?? "")) errors["entityType"] = ["Must be bf_batch or bf_recipe."];
        else if (!OverrideTargets.IsAllowed(c.EntityType!, c.Field ?? "")) errors["field"] = [$"Cannot be overridden. Choose one of: {string.Join(", ", OverrideTargets.Fields[c.EntityType!])}."];
        else if (OverlayRules.Validate(c.EntityType!, c.Field!, c.Value) is { } problem) errors["value"] = [problem];
        if (string.IsNullOrWhiteSpace(c.EntityId)) errors["entityId"] = ["Required."];
        return errors;
    }

    public IReadOnlyDictionary<string, string[]> Validate(KeepOverrideCommand c) =>
        string.IsNullOrWhiteSpace(c.Version) ? new Dictionary<string, string[]> { ["version"] = ["Version is required."] } : new Dictionary<string, string[]>();

    public IReadOnlyDictionary<string, string[]> Validate(ClearOverrideCommand c) =>
        string.IsNullOrWhiteSpace(c.Version) ? new Dictionary<string, string[]> { ["version"] = ["Version is required."] } : new Dictionary<string, string[]>();
}

public sealed class SetOverrideHandler(BrewTrackDb db) : ICommandHandler<SetOverrideCommand, OverrideDto>
{
    public async Task<OverrideDto> HandleAsync(SetOverrideCommand command, CommandScope scope, CancellationToken ct)
    {
        string? upstream;
        if (command.EntityType == OverrideTargets.Batch)
        {
            var batch = await db.BfBatches.AsNoTracking().FirstOrDefaultAsync(x => x.Id == command.EntityId, ct)
                ?? throw AppException.NotFound("That batch is not in the Brewfather copy.");
            upstream = OverlayRules.BatchValue(batch, command.Field);
        }
        else
        {
            var recipe = await db.BfRecipes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == command.EntityId, ct)
                ?? throw AppException.NotFound("That recipe is not in the Brewfather copy.");
            upstream = OverlayRules.RecipeValue(recipe, command.Field);
        }

        var value = command.Value.Trim();
        var at = RowJson.Micro(scope.At);
        var row = await db.Overrides.FirstOrDefaultAsync(x => x.EntityType == command.EntityType && x.EntityId == command.EntityId && x.Field == command.Field, ct);
        if (row is null)
        {
            row = new OverrideRow
            {
                Id = Guid.CreateVersion7(), EntityType = command.EntityType, EntityId = command.EntityId, Field = command.Field,
                Value = value, UpstreamValue = upstream, CreatedAt = at, UpdatedAt = at,
            };
            db.Overrides.Add(row);
            scope.Record("override", row.Id, AuditActions.Create, null, RowMapper<OverrideRow>.ToJson(row));
        }
        else
        {
            var before = RowMapper<OverrideRow>.ToJson(row);
            row.Value = value;
            if (System.Text.Json.Nodes.JsonNode.DeepEquals(before, RowMapper<OverrideRow>.ToJson(row))) return OverrideDto.From(row);
            row.UpdatedAt = at;
            scope.Record("override", row.Id, AuditActions.Update, before, RowMapper<OverrideRow>.ToJson(row));
        }
        await db.SaveChangesAsync(ct);
        return OverrideDto.From(row);
    }
}

public sealed class KeepOverrideHandler(BrewTrackDb db) : ICommandHandler<KeepOverrideCommand, OverrideDto>
{
    public async Task<OverrideDto> HandleAsync(KeepOverrideCommand command, CommandScope scope, CancellationToken ct)
    {
        var row = await db.Overrides.FirstOrDefaultAsync(x => x.Id == command.Id, ct) ?? throw AppException.NotFound("There is no such override.");
        BrewSupport.CheckVersion(command.Version, row.Version, "override", () => OverrideDto.From(row));
        if (row.DriftValue is null)
            throw AppException.Conflict("NO_DRIFT", "Nothing to resolve", "Brewfather has not changed this field since the override was made.");

        var before = RowMapper<OverrideRow>.ToJson(row);
        OverlayRules.Keep(row);
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("override", row.Id, AuditActions.Update, before, RowMapper<OverrideRow>.ToJson(row));
        await db.SaveChangesAsync(ct);
        return OverrideDto.From(row);
    }
}

public sealed class ClearOverrideHandler(BrewTrackDb db) : ICommandHandler<ClearOverrideCommand, OverrideDto>
{
    public async Task<OverrideDto> HandleAsync(ClearOverrideCommand command, CommandScope scope, CancellationToken ct)
    {
        var row = await db.Overrides.FirstOrDefaultAsync(x => x.Id == command.Id, ct) ?? throw AppException.NotFound("There is no such override.");
        BrewSupport.CheckVersion(command.Version, row.Version, "override", () => OverrideDto.From(row));
        var dto = OverrideDto.From(row);
        scope.Record("override", row.Id, AuditActions.Delete, RowMapper<OverrideRow>.ToJson(row), null);
        db.Overrides.Remove(row);
        await db.SaveChangesAsync(ct);
        return dto;
    }
}

/// <summary>
/// Finds the live brew linked to a cached batch, or makes one (V14). Shared by "create a brew from a batch" and by competition
/// entries, which accept a batch when the beer was never planned in the app.
/// </summary>
public sealed class BrewFromBatch(BrewTrackDb db)
{
    /// <returns>The brew, and whether it was just created. A brew that already exists is returned untouched, with nothing audited.</returns>
    public async Task<(BrewRow Brew, bool Created)> EnsureAsync(string batchId, CommandScope scope, CancellationToken ct)
    {
        var linked = await db.Brews.FirstOrDefaultAsync(b => b.BfBatchId == batchId && b.DeletedAt == null, ct);
        if (linked is not null) return (linked, false);

        var batch = await db.BfBatches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == batchId, ct)
            ?? throw AppException.NotFound("That batch is not in the Brewfather copy.");
        var overrides = await db.Overrides.AsNoTracking().Where(o => o.EntityType == OverrideTargets.Batch && o.EntityId == batch.Id).ToListAsync(ct);
        string? Effective(string field) => OverlayRules.Effective(OverlayRules.BatchValue(batch, field), overrides.FirstOrDefault(o => o.Field == field));

        var at = RowJson.Micro(scope.At);
        var row = new BrewRow
        {
            Id = Guid.CreateVersion7(),
            Name = Effective("name") ?? batch.Name,
            Style = Effective("styleName"),
            Colour = BrewRules.NextColour(await db.Brews.Where(x => x.DeletedAt == null).Select(x => x.Colour).ToListAsync(ct)),
            VolumeL = batch.BatchSizeL is { } size and > 0 ? Math.Round((decimal)size, 2) : null,
            Source = BrewSources.FromBatch,
            BfBatchId = batch.Id,
            BfRecipeId = batch.RecipeId,
            CreatedAt = at,
            UpdatedAt = at,
        };
        db.Brews.Add(row);
        scope.Record("brew", row.Id, AuditActions.Create, null, RowJson.Brew(row));
        await db.SaveChangesAsync(ct);
        return (row, true);
    }
}

public sealed class CreateBrewFromBatchHandler(BrewFromBatch fromBatch, BrewSupport support) : ICommandHandler<CreateBrewFromBatchCommand, BrewDto>
{
    public async Task<BrewDto> HandleAsync(CreateBrewFromBatchCommand command, CommandScope scope, CancellationToken ct)
    {
        var monday = await support.CurrentMondayAsync(ct);
        var (brew, _) = await fromBatch.EnsureAsync(command.BatchId, scope, ct);
        return BrewDto.From(brew, monday);
    }
}
