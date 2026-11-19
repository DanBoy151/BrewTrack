using BrewTrack.Api.Common;
using BrewTrack.Api.Kegs;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Rows;
using BrewTrack.Api.Taps;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Brews;

public sealed record CreateBrewCommand(
    string Name, string? Style, string? Colour, decimal? VolumeL, string? Notes,
    Guid? FermenterId, DateOnly? StartWeek, int? DurationWeeks, string? BfBatchId = null, string? BfRecipeId = null) : ICommand<BrewDto>;

public sealed record UpdateBrewCommand(
    Guid Id, string Name, string? Style, string Colour, decimal? VolumeL, string? Notes,
    Guid? FermenterId, DateOnly? StartWeek, int? DurationWeeks, string Version, string? BfBatchId = null, string? BfRecipeId = null) : ICommand<BrewDto>;

public sealed record MoveBrewCommand(Guid Id, Guid FermenterId, DateOnly StartWeek, string Version) : ICommand<BrewDto>;

public sealed record ResizeBrewCommand(Guid Id, DateOnly StartWeek, int DurationWeeks, string Version) : ICommand<BrewDto>;

public sealed record UnscheduleBrewCommand(Guid Id, string Version) : ICommand<BrewDto>;

public sealed record DuplicateBrewCommand(Guid Id) : ICommand<BrewDto>;

/// <param name="Force">Needed when keg fills still use the brew: their label keeps the name, and queue items for the brew are removed.</param>
public sealed record DeleteBrewCommand(Guid Id, string Version, bool Force = false) : ICommand<BrewDto>;

public sealed record RestoreBrewCommand(Guid Id, string Version) : ICommand<BrewDto>;

/// <summary>Field rules shared by the brew commands.</summary>
public static class BrewValidation
{
    public const int MaxName = 120;
    public const int MaxStyle = 80;
    public const decimal MaxVolume = 99999.99m;

    public static Dictionary<string, string[]> Fields(string? name, string? style, string? colour, decimal? volumeL, string? notes)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(name)) errors["name"] = ["Name is required."];
        else if (name.Trim().Length > MaxName) errors["name"] = [$"Name must be {MaxName} characters or fewer."];
        if (style is { Length: > MaxStyle }) errors["style"] = [$"Style must be {MaxStyle} characters or fewer."];
        if (colour is not null && !BrewRules.IsColour(colour)) errors["colour"] = ["Colour must look like #3A86FF."];
        if (volumeL is { } v && (v <= 0 || v > MaxVolume)) errors["volumeL"] = ["Volume must be more than 0 litres."];
        if (notes is { Length: > 2000 }) errors["notes"] = ["Notes must be 2000 characters or fewer."];
        return errors;
    }

    public static Dictionary<string, string[]> WithVersion(Dictionary<string, string[]> errors, string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) errors["version"] = ["Version is required."];
        return errors;
    }

    public static Dictionary<string, string[]> Merge(Dictionary<string, string[]> a, Dictionary<string, string[]> b)
    {
        foreach (var (key, value) in b) a[key] = value;
        return a;
    }
}

public sealed class BrewValidators :
    IValidator<CreateBrewCommand>, IValidator<UpdateBrewCommand>, IValidator<MoveBrewCommand>,
    IValidator<ResizeBrewCommand>, IValidator<UnscheduleBrewCommand>, IValidator<DeleteBrewCommand>,
    IValidator<RestoreBrewCommand>
{
    public IReadOnlyDictionary<string, string[]> Validate(CreateBrewCommand c) =>
        BrewValidation.Merge(BrewValidation.Fields(c.Name, c.Style, c.Colour, c.VolumeL, c.Notes),
            BrewRules.CheckSlot(c.FermenterId, c.StartWeek, c.DurationWeeks));

    public IReadOnlyDictionary<string, string[]> Validate(UpdateBrewCommand c) =>
        BrewValidation.WithVersion(
            BrewValidation.Merge(BrewValidation.Fields(c.Name, c.Style, c.Colour, c.VolumeL, c.Notes),
                BrewRules.CheckSlot(c.FermenterId, c.StartWeek, c.DurationWeeks)),
            c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(MoveBrewCommand c) =>
        BrewValidation.WithVersion(BrewRules.CheckSlot(c.FermenterId, c.StartWeek, 1), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(ResizeBrewCommand c) =>
        BrewValidation.WithVersion(BrewRules.CheckSlot(Guid.Empty, c.StartWeek, c.DurationWeeks), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(UnscheduleBrewCommand c) =>
        BrewValidation.WithVersion(new(), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(DeleteBrewCommand c) =>
        BrewValidation.WithVersion(new(), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(RestoreBrewCommand c) =>
        BrewValidation.WithVersion(new(), c.Version);
}

public sealed class CreateBrewHandler(BrewTrackDb db, BrewSupport support)
    : ICommandHandler<CreateBrewCommand, BrewDto>
{
    public async Task<BrewDto> HandleAsync(CreateBrewCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        if (command.FermenterId is { } fermenterId) await support.RequireActiveFermenterAsync(fermenterId, cancellationToken);

        var colour = command.Colour
            ?? BrewRules.NextColour(await db.Brews.Where(x => x.DeletedAt == null).Select(x => x.Colour).ToListAsync(cancellationToken));
        var at = RowJson.Micro(scope.At);
        var row = new BrewRow
        {
            Id = Guid.CreateVersion7(),
            Name = command.Name.Trim(),
            Style = Blank(command.Style),
            Colour = colour.ToUpperInvariant(),
            FermenterId = command.FermenterId,
            StartWeek = command.StartWeek,
            DurationWeeks = command.DurationWeeks,
            VolumeL = command.VolumeL is { } v ? Math.Round(v, 2) : null,
            Notes = Blank(command.Notes),
            CreatedAt = at,
            UpdatedAt = at,
        };
        await support.ApplyTagsAsync(row, command.BfBatchId, command.BfRecipeId, cancellationToken);
        db.Brews.Add(row);
        scope.Record("brew", row.Id, AuditActions.Create, null, RowJson.Brew(row));
        await db.SaveChangesAsync(cancellationToken);
        await support.WarnOverlapsAsync(scope, row, cancellationToken);
        return BrewDto.From(row, await support.CurrentMondayAsync(cancellationToken));
    }

    internal static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

public sealed class UpdateBrewHandler(BrewTrackDb db, BrewSupport support)
    : ICommandHandler<UpdateBrewCommand, BrewDto>
{
    public async Task<BrewDto> HandleAsync(UpdateBrewCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireBrewAsync(command.Id, cancellationToken);
        var today = await support.CurrentMondayAsync(cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "brew", () => BrewDto.From(row, today));

        // A brew may stay in a fermenter that has since been retired, but cannot be put into one.
        if (command.FermenterId is { } fermenterId && fermenterId != row.FermenterId)
            await support.RequireActiveFermenterAsync(fermenterId, cancellationToken);

        var before = RowJson.Brew(row);
        row.Name = command.Name.Trim();
        row.Style = CreateBrewHandler.Blank(command.Style);
        row.Colour = command.Colour.ToUpperInvariant();
        row.VolumeL = command.VolumeL is { } v ? Math.Round(v, 2) : null;
        row.Notes = CreateBrewHandler.Blank(command.Notes);
        row.FermenterId = command.FermenterId;
        row.StartWeek = command.StartWeek;
        row.DurationWeeks = command.DurationWeeks;
        await support.ApplyTagsAsync(row, command.BfBatchId, command.BfRecipeId, cancellationToken);

        if (System.Text.Json.Nodes.JsonNode.DeepEquals(before, RowJson.Brew(row)))
            return BrewDto.From(row, today);   // nothing changed

        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("brew", row.Id, AuditActions.Update, before, RowJson.Brew(row));
        await db.SaveChangesAsync(cancellationToken);
        await support.WarnOverlapsAsync(scope, row, cancellationToken);
        return BrewDto.From(row, today);
    }
}

public sealed class MoveBrewHandler(BrewTrackDb db, BrewSupport support)
    : ICommandHandler<MoveBrewCommand, BrewDto>
{
    public async Task<BrewDto> HandleAsync(MoveBrewCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireBrewAsync(command.Id, cancellationToken);
        var today = await support.CurrentMondayAsync(cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "brew", () => BrewDto.From(row, today));
        await support.RequireActiveFermenterAsync(command.FermenterId, cancellationToken);

        // A brew with no slot is placed with the default length.
        var duration = row.DurationWeeks ?? await DefaultDurationAsync(db, cancellationToken);
        var before = RowJson.Brew(row);
        row.FermenterId = command.FermenterId;
        row.StartWeek = command.StartWeek;
        row.DurationWeeks = duration;

        if (System.Text.Json.Nodes.JsonNode.DeepEquals(before, RowJson.Brew(row))) return BrewDto.From(row, today);

        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("brew", row.Id, AuditActions.Update, before, RowJson.Brew(row));
        await db.SaveChangesAsync(cancellationToken);
        await support.WarnOverlapsAsync(scope, row, cancellationToken);
        return BrewDto.From(row, today);
    }

    internal static async Task<int> DefaultDurationAsync(BrewTrackDb db, CancellationToken cancellationToken)
    {
        var setting = await db.Settings.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Key == "calendar.default_duration_weeks", cancellationToken);
        return setting is not null && int.TryParse(setting.Value, out var weeks) && weeks >= 1 ? weeks : 3;
    }
}

public sealed class ResizeBrewHandler(BrewTrackDb db, BrewSupport support)
    : ICommandHandler<ResizeBrewCommand, BrewDto>
{
    public async Task<BrewDto> HandleAsync(ResizeBrewCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireBrewAsync(command.Id, cancellationToken);
        var today = await support.CurrentMondayAsync(cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "brew", () => BrewDto.From(row, today));
        if (row.FermenterId is null)
        {
            throw new AppException("SLOT_INCOMPLETE", 400, "Brew has no slot",
                "An unscheduled brew cannot be resized. Move it onto the calendar first.");
        }

        var before = RowJson.Brew(row);
        row.StartWeek = command.StartWeek;
        row.DurationWeeks = command.DurationWeeks;
        if (System.Text.Json.Nodes.JsonNode.DeepEquals(before, RowJson.Brew(row))) return BrewDto.From(row, today);

        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("brew", row.Id, AuditActions.Update, before, RowJson.Brew(row));
        await db.SaveChangesAsync(cancellationToken);
        await support.WarnOverlapsAsync(scope, row, cancellationToken);
        return BrewDto.From(row, today);
    }
}

public sealed class UnscheduleBrewHandler(BrewTrackDb db, BrewSupport support)
    : ICommandHandler<UnscheduleBrewCommand, BrewDto>
{
    public async Task<BrewDto> HandleAsync(UnscheduleBrewCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireBrewAsync(command.Id, cancellationToken);
        var today = await support.CurrentMondayAsync(cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "brew", () => BrewDto.From(row, today));
        if (row.FermenterId is null) return BrewDto.From(row, today);

        var before = RowJson.Brew(row);
        row.FermenterId = null;
        row.StartWeek = null;
        row.DurationWeeks = null;
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("brew", row.Id, AuditActions.Update, before, RowJson.Brew(row));
        await db.SaveChangesAsync(cancellationToken);
        return BrewDto.From(row, today);
    }
}

public sealed class DuplicateBrewHandler(BrewTrackDb db, BrewSupport support)
    : ICommandHandler<DuplicateBrewCommand, BrewDto>
{
    public async Task<BrewDto> HandleAsync(DuplicateBrewCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var source = await support.RequireBrewAsync(command.Id, cancellationToken);
        var at = RowJson.Micro(scope.At);

        var copy = new BrewRow
        {
            Id = Guid.CreateVersion7(),
            Name = $"{source.Name} (copy)",
            Style = source.Style,
            Colour = source.Colour,
            VolumeL = source.VolumeL,
            Notes = source.Notes,
            CreatedAt = at,
            UpdatedAt = at,
        };
        if (source.Slot is { } slot)
        {
            await support.RequireActiveFermenterAsync(slot.FermenterId, cancellationToken);
            var others = (await support.ActiveSlotsAsync(slot.FermenterId, cancellationToken)).Select(o => o.Slot);
            copy.FermenterId = slot.FermenterId;
            copy.DurationWeeks = slot.DurationWeeks;
            copy.StartWeek = BrewRules.NextFreeStart(slot, others);
        }

        db.Brews.Add(copy);
        scope.Record("brew", copy.Id, AuditActions.Create, null, RowJson.Brew(copy));
        await db.SaveChangesAsync(cancellationToken);
        return BrewDto.From(copy, await support.CurrentMondayAsync(cancellationToken));
    }
}

public sealed class DeleteBrewHandler(BrewTrackDb db, BrewSupport support, TapSupport taps)
    : ICommandHandler<DeleteBrewCommand, BrewDto>
{
    public async Task<BrewDto> HandleAsync(DeleteBrewCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireBrewAsync(command.Id, cancellationToken);
        var today = await support.CurrentMondayAsync(cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "brew", () => BrewDto.From(row, today));

        var fills = await db.KegFills.Where(x => x.BrewId == row.Id).ToListAsync(cancellationToken);
        if (fills.Count > 0 && !command.Force)
        {
            throw AppException.Conflict("BREW_HAS_KEG_FILLS", "This brew has been kegged",
                $"{fills.Count} keg fill{(fills.Count == 1 ? "" : "s")} use {row.Name}. Delete it anyway with force=true: the fills keep the name.");
        }

        // The fills keep the beer's name once the brew is gone (Data Model, section 7.1), and a queued brew leaves its queues.
        foreach (var fill in fills.Where(f => string.IsNullOrWhiteSpace(f.Label)))
        {
            var fillBefore = RowMapper<KegFillRow>.ToJson(fill);
            fill.Label = row.Name;
            fill.UpdatedAt = RowJson.Micro(scope.At);
            scope.Record("keg_fill", fill.Id, AuditActions.Update, fillBefore, RowMapper<KegFillRow>.ToJson(fill));
        }
        await db.SaveChangesAsync(cancellationToken);
        await taps.RemoveQueueItemsAsync(scope, await db.TapQueueItems.Where(x => x.BrewId == row.Id).ToListAsync(cancellationToken), cancellationToken);

        var before = RowJson.Brew(row);
        row.DeletedAt = RowJson.Micro(scope.At);
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("brew", row.Id, AuditActions.Delete, before, RowJson.Brew(row));
        await db.SaveChangesAsync(cancellationToken);
        return BrewDto.From(row, today);
    }
}

public sealed class RestoreBrewHandler(BrewTrackDb db, BrewSupport support)
    : ICommandHandler<RestoreBrewCommand, BrewDto>
{
    public async Task<BrewDto> HandleAsync(RestoreBrewCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await db.Brews.FirstOrDefaultAsync(x => x.Id == command.Id, cancellationToken)
            ?? throw AppException.NotFound("There is no brew with that id.");
        var today = await support.CurrentMondayAsync(cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "brew", () => BrewDto.From(row, today));
        if (row.DeletedAt is null) return BrewDto.From(row, today);

        var before = RowJson.Brew(row);
        row.DeletedAt = null;
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("brew", row.Id, AuditActions.Restore, before, RowJson.Brew(row));
        await db.SaveChangesAsync(cancellationToken);
        await support.WarnOverlapsAsync(scope, row, cancellationToken);
        return BrewDto.From(row, today);
    }
}
