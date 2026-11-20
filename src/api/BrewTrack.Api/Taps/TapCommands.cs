using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Kegs;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Rows;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Taps;

// ---- Commands -------------------------------------------------------------------------------------------------

/// <summary>Locations and types share one set of commands. <c>Kind</c> is <c>location</c> or <c>type</c>.</summary>
public sealed record CreateLookupCommand(string Kind, string Name, string? Colour = null) : ICommand<LookupDto>;

public sealed record UpdateLookupCommand(string Kind, Guid Id, string Name, string Version, string? Colour = null) : ICommand<LookupDto>;

public sealed record RetireLookupCommand(string Kind, Guid Id, string Version) : ICommand<LookupDto>;

public sealed record RestoreLookupCommand(string Kind, Guid Id, string Version) : ICommand<LookupDto>;

public sealed record ReorderLookupCommand(string Kind, IReadOnlyList<Guid> Ids) : ICommand<IReadOnlyList<LookupDto>>;

public sealed record CreateTapCommand(string Name, Guid LocationId, Guid TypeId, string? Notes) : ICommand<TapDto>;

public sealed record UpdateTapCommand(Guid Id, string Name, Guid LocationId, Guid TypeId, string? Notes, string Version) : ICommand<TapDto>;

public sealed record RetireTapCommand(Guid Id, string Version) : ICommand<TapDto>;

public sealed record RestoreTapCommand(Guid Id, string Version) : ICommand<TapDto>;

public sealed record ReorderTapsCommand(IReadOnlyList<TapOrderItem> Items) : ICommand<IReadOnlyList<TapDto>>;

public sealed record AssignKegToTapCommand(Guid TapId, Guid KegFillId, DateTimeOffset? At, bool MoveFromTap, bool Replace) : ICommand<AssignResult>;

public sealed record ClearTapCommand(Guid TapId, DateTimeOffset? At) : ICommand<ClearResult>;

public sealed record AddQueueItemCommand(Guid TapId, Guid BrewId, Guid? KegFillId, DateOnly? IndicativeDate, string? Notes, int? Position) : ICommand<QueueItemDto>;

public sealed record UpdateQueueItemCommand(Guid Id, Guid? KegFillId, DateOnly? IndicativeDate, string? Notes, Guid? TapId, string Version) : ICommand<QueueItemDto>;

public sealed record ReorderQueueCommand(Guid TapId, IReadOnlyList<Guid> ItemIds) : ICommand<IReadOnlyList<QueueItemDto>>;

public sealed record RemoveQueueItemCommand(Guid Id, string Version) : ICommand<QueueItemDto>;

// ---- Validation -----------------------------------------------------------------------------------------------

public sealed class TapValidators :
    IValidator<CreateLookupCommand>, IValidator<UpdateLookupCommand>, IValidator<RetireLookupCommand>, IValidator<RestoreLookupCommand>,
    IValidator<ReorderLookupCommand>, IValidator<CreateTapCommand>, IValidator<UpdateTapCommand>, IValidator<RetireTapCommand>,
    IValidator<RestoreTapCommand>, IValidator<ReorderTapsCommand>, IValidator<AssignKegToTapCommand>, IValidator<ClearTapCommand>,
    IValidator<AddQueueItemCommand>, IValidator<UpdateQueueItemCommand>, IValidator<ReorderQueueCommand>, IValidator<RemoveQueueItemCommand>
{
    public const int MaxName = 60;

    private static Dictionary<string, string[]> Name(string? name)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(name)) errors["name"] = ["Name is required."];
        else if (name.Trim().Length > MaxName) errors["name"] = [$"Name must be {MaxName} characters or fewer."];
        return errors;
    }

    private static Dictionary<string, string[]> Kind(string? kind, Dictionary<string, string[]> errors)
    {
        if (!LookupKinds.IsValid(kind)) errors["kind"] = ["Must be location or type."];
        return errors;
    }

    private static Dictionary<string, string[]> Notes(Dictionary<string, string[]> errors, string? notes)
    {
        if (notes is { Length: > 2000 }) errors["notes"] = ["Notes must be 2000 characters or fewer."];
        return errors;
    }

    private static Dictionary<string, string[]> Colour(Dictionary<string, string[]> errors, string? colour)
    {
        if (colour is not null && !LocationColours.IsValid(colour)) errors["colour"] = ["Use a colour like #3A86FF."];
        return errors;
    }

    public IReadOnlyDictionary<string, string[]> Validate(CreateLookupCommand c) => Colour(Kind(c.Kind, Name(c.Name)), c.Colour);

    public IReadOnlyDictionary<string, string[]> Validate(UpdateLookupCommand c) => KegValidation.Version(Colour(Kind(c.Kind, Name(c.Name)), c.Colour), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(RetireLookupCommand c) => KegValidation.Version(Kind(c.Kind, new()), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(RestoreLookupCommand c) => KegValidation.Version(Kind(c.Kind, new()), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(ReorderLookupCommand c) => Kind(c.Kind, KegValidation.Ids(c.Ids, "item"));

    public IReadOnlyDictionary<string, string[]> Validate(CreateTapCommand c) => Notes(Name(c.Name), c.Notes);

    public IReadOnlyDictionary<string, string[]> Validate(UpdateTapCommand c) => KegValidation.Version(Notes(Name(c.Name), c.Notes), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(RetireTapCommand c) => KegValidation.Version(new(), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(RestoreTapCommand c) => KegValidation.Version(new(), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(ReorderTapsCommand c)
    {
        var errors = new Dictionary<string, string[]>();
        if (c.Items is null || c.Items.Count == 0) errors["items"] = ["Give the complete ordered list of taps."];
        else if (c.Items.Select(i => i.Id).Distinct().Count() != c.Items.Count) errors["items"] = ["A tap is listed twice."];
        return errors;
    }

    public IReadOnlyDictionary<string, string[]> Validate(AssignKegToTapCommand c) => new Dictionary<string, string[]>();

    public IReadOnlyDictionary<string, string[]> Validate(ClearTapCommand c) => new Dictionary<string, string[]>();

    public IReadOnlyDictionary<string, string[]> Validate(AddQueueItemCommand c)
    {
        var errors = Notes(new(), c.Notes);
        if (c.Position is < 1) errors["position"] = ["Positions start at 1."];
        return errors;
    }

    public IReadOnlyDictionary<string, string[]> Validate(UpdateQueueItemCommand c) => KegValidation.Version(Notes(new(), c.Notes), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(ReorderQueueCommand c) => KegValidation.Ids(c.ItemIds, "queue item");

    public IReadOnlyDictionary<string, string[]> Validate(RemoveQueueItemCommand c) => KegValidation.Version(new(), c.Version);
}

// ---- Location and type handlers -------------------------------------------------------------------------------

/// <summary>The shared work for locations and types. The two tables have the same shape, so one generic body serves both.</summary>
internal static class LookupOps
{
    public static string Entity(string kind) => kind == LookupKinds.Location ? "tap_location" : "tap_type";

    public static AppException NameTaken(string kind, string name) =>
        AppException.Conflict(kind == LookupKinds.Location ? "LOCATION_NAME_TAKEN" : "TYPE_NAME_TAKEN", "Name already used",
            $"There is already an active tap {kind} called {name}.",
            new Dictionary<string, string[]> { ["name"] = [$"Already used by an active tap {kind}."] });

    public static Task<bool> NameTakenAsync<T>(BrewTrackDb db, string name, Guid? exceptId, CancellationToken ct) where T : LookupRow
    {
        var lower = name.Trim().ToLowerInvariant();
        return db.Set<T>().AnyAsync(x => x.RetiredAt == null && x.Id != exceptId && x.Name.ToLower() == lower, ct);
    }

    public static async Task<T> RequireAsync<T>(BrewTrackDb db, Guid id, string kind, CancellationToken ct) where T : LookupRow =>
        await db.Set<T>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound($"There is no tap {kind} with that id.");

    /// <summary>Activates the right generic body for a kind.</summary>
    public static Task<TResult> ByKind<TResult>(string kind, Func<Task<TResult>> location, Func<Task<TResult>> type) =>
        kind == LookupKinds.Location ? location() : type();
}

public sealed class CreateLookupHandler(BrewTrackDb db) : ICommandHandler<CreateLookupCommand, LookupDto>
{
    public Task<LookupDto> HandleAsync(CreateLookupCommand command, CommandScope scope, CancellationToken ct) =>
        LookupOps.ByKind(command.Kind, () => Run<TapLocationRow>(command, scope, ct), () => Run<TapTypeRow>(command, scope, ct));

    private async Task<LookupDto> Run<T>(CreateLookupCommand command, CommandScope scope, CancellationToken ct) where T : LookupRow, new()
    {
        var name = command.Name.Trim();
        if (await LookupOps.NameTakenAsync<T>(db, name, null, ct)) throw LookupOps.NameTaken(command.Kind, name);
        var at = RowJson.Micro(scope.At);
        var row = new T
        {
            Id = Guid.CreateVersion7(), Name = name, CreatedAt = at, UpdatedAt = at,
            SortOrder = (await db.Set<T>().MaxAsync(x => (int?)x.SortOrder, ct) ?? -1) + 1,
        };
        if (row is TapLocationRow location)
        {
            var inUse = await db.TapLocations.AsNoTracking().Where(x => x.RetiredAt == null).Select(x => x.Colour).ToListAsync(ct);
            location.Colour = command.Colour?.ToUpperInvariant() ?? LocationColours.NextDefault(inUse);
        }
        db.Set<T>().Add(row);
        scope.Record(LookupOps.Entity(command.Kind), row.Id, AuditActions.Create, null, RowMapper<T>.ToJson(row));
        await db.SaveChangesAsync(ct);
        return LookupDto.From(row);
    }
}

public sealed class UpdateLookupHandler(BrewTrackDb db) : ICommandHandler<UpdateLookupCommand, LookupDto>
{
    public Task<LookupDto> HandleAsync(UpdateLookupCommand command, CommandScope scope, CancellationToken ct) =>
        LookupOps.ByKind(command.Kind, () => Run<TapLocationRow>(command, scope, ct), () => Run<TapTypeRow>(command, scope, ct));

    private async Task<LookupDto> Run<T>(UpdateLookupCommand command, CommandScope scope, CancellationToken ct) where T : LookupRow, new()
    {
        var row = await LookupOps.RequireAsync<T>(db, command.Id, command.Kind, ct);
        BrewSupport.CheckVersion(command.Version, row.Version, command.Kind, () => LookupDto.From(row));
        var name = command.Name.Trim();
        if (row.RetiredAt is null && await LookupOps.NameTakenAsync<T>(db, name, row.Id, ct)) throw LookupOps.NameTaken(command.Kind, name);
        var newColour = row is TapLocationRow && command.Colour is not null ? command.Colour.ToUpperInvariant() : null;
        var colourChanged = newColour is not null && !string.Equals(newColour, ((TapLocationRow)(object)row).Colour, StringComparison.Ordinal);
        if (row.Name == name && !colourChanged) return LookupDto.From(row);

        var before = RowMapper<T>.ToJson(row);
        row.Name = name;
        if (colourChanged) ((TapLocationRow)(object)row).Colour = newColour;
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record(LookupOps.Entity(command.Kind), row.Id, AuditActions.Update, before, RowMapper<T>.ToJson(row));
        await db.SaveChangesAsync(ct);
        return LookupDto.From(row);
    }
}

public sealed class RetireLookupHandler(BrewTrackDb db) : ICommandHandler<RetireLookupCommand, LookupDto>
{
    public Task<LookupDto> HandleAsync(RetireLookupCommand command, CommandScope scope, CancellationToken ct) =>
        LookupOps.ByKind(command.Kind, () => Run<TapLocationRow>(command, scope, ct), () => Run<TapTypeRow>(command, scope, ct));

    private async Task<LookupDto> Run<T>(RetireLookupCommand command, CommandScope scope, CancellationToken ct) where T : LookupRow, new()
    {
        var row = await LookupOps.RequireAsync<T>(db, command.Id, command.Kind, ct);
        BrewSupport.CheckVersion(command.Version, row.Version, command.Kind, () => LookupDto.From(row));
        if (row.RetiredAt is not null) return LookupDto.From(row);

        // Taps keep a retired location or type (V10). The user is told which taps still use it.
        var users = await db.Taps.AsNoTracking()
            .Where(t => t.RetiredAt == null && (command.Kind == LookupKinds.Location ? t.LocationId == row.Id : t.TypeId == row.Id))
            .Select(t => t.Id).ToListAsync(ct);
        if (users.Count > 0)
        {
            scope.Warn(new Warning(command.Kind == LookupKinds.Location ? "LOCATION_IN_USE" : "TYPE_IN_USE",
                $"{users.Count} tap{(users.Count == 1 ? " still uses" : "s still use")} {row.Name}. They keep it.",
                LookupOps.Entity(command.Kind), row.Id, users));
        }

        var before = RowMapper<T>.ToJson(row);
        row.RetiredAt = RowJson.Micro(scope.At);
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record(LookupOps.Entity(command.Kind), row.Id, AuditActions.Retire, before, RowMapper<T>.ToJson(row));
        await db.SaveChangesAsync(ct);
        return LookupDto.From(row);
    }
}

public sealed class RestoreLookupHandler(BrewTrackDb db) : ICommandHandler<RestoreLookupCommand, LookupDto>
{
    public Task<LookupDto> HandleAsync(RestoreLookupCommand command, CommandScope scope, CancellationToken ct) =>
        LookupOps.ByKind(command.Kind, () => Run<TapLocationRow>(command, scope, ct), () => Run<TapTypeRow>(command, scope, ct));

    private async Task<LookupDto> Run<T>(RestoreLookupCommand command, CommandScope scope, CancellationToken ct) where T : LookupRow, new()
    {
        var row = await LookupOps.RequireAsync<T>(db, command.Id, command.Kind, ct);
        BrewSupport.CheckVersion(command.Version, row.Version, command.Kind, () => LookupDto.From(row));
        if (row.RetiredAt is null) return LookupDto.From(row);
        if (await LookupOps.NameTakenAsync<T>(db, row.Name, row.Id, ct)) throw LookupOps.NameTaken(command.Kind, row.Name);

        var before = RowMapper<T>.ToJson(row);
        row.RetiredAt = null;
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record(LookupOps.Entity(command.Kind), row.Id, AuditActions.Restore, before, RowMapper<T>.ToJson(row));
        await db.SaveChangesAsync(ct);
        return LookupDto.From(row);
    }
}

public sealed class ReorderLookupHandler(BrewTrackDb db) : ICommandHandler<ReorderLookupCommand, IReadOnlyList<LookupDto>>
{
    public Task<IReadOnlyList<LookupDto>> HandleAsync(ReorderLookupCommand command, CommandScope scope, CancellationToken ct) =>
        LookupOps.ByKind(command.Kind, () => Run<TapLocationRow>(command, scope, ct), () => Run<TapTypeRow>(command, scope, ct));

    private async Task<IReadOnlyList<LookupDto>> Run<T>(ReorderLookupCommand command, CommandScope scope, CancellationToken ct) where T : LookupRow, new()
    {
        var active = await db.Set<T>().Where(x => x.RetiredAt == null).ToListAsync(ct);
        if (!TapRules.IsCompleteOrder(active.Select(x => x.Id).ToList(), command.Ids))
            throw KegValidation.Invalid("ids", $"Must list every active tap {command.Kind} exactly once.");

        var byId = active.ToDictionary(x => x.Id);
        for (var position = 0; position < command.Ids.Count; position++)
        {
            var row = byId[command.Ids[position]];
            if (row.SortOrder == position) continue;
            var before = RowMapper<T>.ToJson(row);
            row.SortOrder = position;
            row.UpdatedAt = RowJson.Micro(scope.At);
            scope.Record(LookupOps.Entity(command.Kind), row.Id, AuditActions.Update, before, RowMapper<T>.ToJson(row));
        }
        await db.SaveChangesAsync(ct);
        return command.Ids.Select(id => LookupDto.From(byId[id])).ToList();
    }
}

// ---- Tap handlers ---------------------------------------------------------------------------------------------

public sealed class CreateTapHandler(BrewTrackDb db, TapSupport support) : ICommandHandler<CreateTapCommand, TapDto>
{
    public async Task<TapDto> HandleAsync(CreateTapCommand command, CommandScope scope, CancellationToken ct)
    {
        var name = command.Name.Trim();
        if (await support.TapNameTakenAsync(name, command.LocationId, null, ct)) throw TapSupport.TapNameTaken(name);
        await support.RequireActiveLocationAsync(command.LocationId, ct);
        await support.RequireActiveTypeAsync(command.TypeId, ct);

        var at = RowJson.Micro(scope.At);
        var row = new TapRow
        {
            Id = Guid.CreateVersion7(), Name = name, LocationId = command.LocationId, TypeId = command.TypeId,
            SortOrder = (await db.Taps.Where(x => x.LocationId == command.LocationId).MaxAsync(x => (int?)x.SortOrder, ct) ?? -1) + 1,
            Notes = KegValidation.Blank(command.Notes), CreatedAt = at, UpdatedAt = at,
        };
        db.Taps.Add(row);
        scope.Record("tap", row.Id, AuditActions.Create, null, RowMapper<TapRow>.ToJson(row));
        await db.SaveChangesAsync(ct);
        return await support.TapDtoAsync(row, ct);
    }
}

public sealed class UpdateTapHandler(BrewTrackDb db, TapSupport support) : ICommandHandler<UpdateTapCommand, TapDto>
{
    public async Task<TapDto> HandleAsync(UpdateTapCommand command, CommandScope scope, CancellationToken ct)
    {
        var row = await support.RequireTapAsync(command.Id, ct);
        var current = await support.TapDtoAsync(row, ct);
        BrewSupport.CheckVersion(command.Version, row.Version, "tap", () => current);
        var name = command.Name.Trim();
        if (row.RetiredAt is null && await support.TapNameTakenAsync(name, command.LocationId, row.Id, ct)) throw TapSupport.TapNameTaken(name);
        // A tap may stay in a location or type that has since been retired, but cannot be moved into one.
        if (command.LocationId != row.LocationId) await support.RequireActiveLocationAsync(command.LocationId, ct);
        if (command.TypeId != row.TypeId) await support.RequireActiveTypeAsync(command.TypeId, ct);

        var before = RowMapper<TapRow>.ToJson(row);
        if (command.LocationId != row.LocationId)
            row.SortOrder = (await db.Taps.Where(x => x.LocationId == command.LocationId).MaxAsync(x => (int?)x.SortOrder, ct) ?? -1) + 1;
        row.Name = name;
        row.LocationId = command.LocationId;
        row.TypeId = command.TypeId;
        row.Notes = KegValidation.Blank(command.Notes);
        if (System.Text.Json.Nodes.JsonNode.DeepEquals(before, RowMapper<TapRow>.ToJson(row))) return current;

        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("tap", row.Id, AuditActions.Update, before, RowMapper<TapRow>.ToJson(row));
        await db.SaveChangesAsync(ct);
        return await support.TapDtoAsync(row, ct);
    }
}

/// <summary>Retiring a tap ends its assignment and removes its queue items in the same command. History stays (Data Model, section 6.2).</summary>
public sealed class RetireTapHandler(BrewTrackDb db, TapSupport support) : ICommandHandler<RetireTapCommand, TapDto>
{
    public async Task<TapDto> HandleAsync(RetireTapCommand command, CommandScope scope, CancellationToken ct)
    {
        var row = await support.RequireTapAsync(command.Id, ct);
        var current = await support.TapDtoAsync(row, ct);
        BrewSupport.CheckVersion(command.Version, row.Version, "tap", () => current);
        if (row.RetiredAt is not null) throw AppException.Conflict("TAP_RETIRED", "Tap is already retired", $"{row.Name} is already retired.");

        var open = await db.TapAssignments.FirstOrDefaultAsync(x => x.TapId == row.Id && x.ToAt == null, ct);
        if (open is not null)
        {
            var before = RowMapper<TapAssignmentRow>.ToJson(open);
            var endedAt = RowJson.Micro(scope.At);
            open.ToAt = endedAt < open.FromAt ? open.FromAt : endedAt;
            scope.Record("tap_assignment", open.Id, AuditActions.Update, before, RowMapper<TapAssignmentRow>.ToJson(open));
            await db.SaveChangesAsync(ct);
        }
        await support.RemoveQueueItemsAsync(scope, await db.TapQueueItems.Where(x => x.TapId == row.Id).ToListAsync(ct), ct);

        var snapshot = RowMapper<TapRow>.ToJson(row);
        row.RetiredAt = RowJson.Micro(scope.At);
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("tap", row.Id, AuditActions.Retire, snapshot, RowMapper<TapRow>.ToJson(row));
        await db.SaveChangesAsync(ct);
        return await support.TapDtoAsync(row, ct);
    }
}

public sealed class RestoreTapHandler(BrewTrackDb db, TapSupport support) : ICommandHandler<RestoreTapCommand, TapDto>
{
    public async Task<TapDto> HandleAsync(RestoreTapCommand command, CommandScope scope, CancellationToken ct)
    {
        var row = await support.RequireTapAsync(command.Id, ct);
        var current = await support.TapDtoAsync(row, ct);
        BrewSupport.CheckVersion(command.Version, row.Version, "tap", () => current);
        if (row.RetiredAt is null) return current;
        if (await support.TapNameTakenAsync(row.Name, row.LocationId, row.Id, ct)) throw TapSupport.TapNameTaken(row.Name);

        var before = RowMapper<TapRow>.ToJson(row);
        row.RetiredAt = null;
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("tap", row.Id, AuditActions.Restore, before, RowMapper<TapRow>.ToJson(row));
        await db.SaveChangesAsync(ct);
        return await support.TapDtoAsync(row, ct);
    }
}

/// <summary>Orders the active taps, and moves taps between locations. The list is complete: every active tap exactly once.</summary>
public sealed class ReorderTapsHandler(BrewTrackDb db, TapSupport support) : ICommandHandler<ReorderTapsCommand, IReadOnlyList<TapDto>>
{
    public async Task<IReadOnlyList<TapDto>> HandleAsync(ReorderTapsCommand command, CommandScope scope, CancellationToken ct)
    {
        var active = await db.Taps.Where(x => x.RetiredAt == null).ToListAsync(ct);
        if (!TapRules.IsCompleteOrder(active.Select(x => x.Id).ToList(), command.Items.Select(i => i.Id).ToList()))
            throw KegValidation.Invalid("items", "Must list every active tap exactly once.");

        var byId = active.ToDictionary(x => x.Id);
        var counters = new Dictionary<Guid, int>();
        foreach (var item in command.Items)
        {
            var row = byId[item.Id];
            if (item.LocationId != row.LocationId) await support.RequireActiveLocationAsync(item.LocationId, ct);
            var position = counters.GetValueOrDefault(item.LocationId);
            counters[item.LocationId] = position + 1;
            if (row.SortOrder == position && row.LocationId == item.LocationId) continue;

            var before = RowMapper<TapRow>.ToJson(row);
            row.SortOrder = position;
            row.LocationId = item.LocationId;
            row.UpdatedAt = RowJson.Micro(scope.At);
            scope.Record("tap", row.Id, AuditActions.Update, before, RowMapper<TapRow>.ToJson(row));
        }
        await db.SaveChangesAsync(ct);

        var dtos = new List<TapDto>();
        foreach (var item in command.Items) dtos.Add(await support.TapDtoAsync(byId[item.Id], ct));
        return dtos;
    }
}

// ---- Assignment handlers --------------------------------------------------------------------------------------

/// <summary>
/// Puts a keg fill on a tap (API Outline, section 7.3; Data Model, section 10). One command: it ends the tap's current
/// assignment, ends the fill's assignment on another tap when asked to move it, inserts the new assignment and removes the
/// queue item it fulfils. The audit rows are written in that order, so undo unwinds them in the reverse order.
/// </summary>
public sealed class AssignKegToTapHandler(BrewTrackDb db, TapSupport support) : ICommandHandler<AssignKegToTapCommand, AssignResult>
{
    public async Task<AssignResult> HandleAsync(AssignKegToTapCommand command, CommandScope scope, CancellationToken ct)
    {
        var tap = await support.RequireActiveTapAsync(command.TapId, ct);
        var fill = await db.KegFills.AsNoTracking().FirstOrDefaultAsync(x => x.Id == command.KegFillId, ct)
            ?? throw AppException.NotFound("There is no keg fill with that id.");
        var at = RowJson.Micro(command.At ?? scope.At);

        var here = await db.TapAssignments.FirstOrDefaultAsync(x => x.TapId == tap.Id && x.ToAt == null, ct);
        if (here is not null && here.KegFillId == fill.Id) return new AssignResult(null, AssignmentDto.From(here), null, null);   // already on this tap

        if (here is not null && !command.Replace)
        {
            throw AppException.Conflict("TAP_ALREADY_HAS_KEG", "The tap already has a keg", $"{tap.Name} has a keg on it. Send replace=true to swap it.");
        }

        var elsewhere = await db.TapAssignments.FirstOrDefaultAsync(x => x.KegFillId == fill.Id && x.ToAt == null, ct);
        if (elsewhere is not null && !command.MoveFromTap)
        {
            var other = await db.Taps.AsNoTracking().FirstAsync(x => x.Id == elsewhere.TapId, ct);
            throw AppException.Conflict("FILL_ALREADY_ON_TAP", "That keg is on another tap", $"It is on {other.Name}. Send moveFromTap=true to move it.",
                new Dictionary<string, string[]> { ["kegFillId"] = [$"Already on {other.Name}."] },
                current: new OnTapDto(other.Id, other.Name, fill.Id));
        }

        foreach (var open in new[] { here, elsewhere }.Where(a => a is not null).Select(a => a!))
        {
            if (at < open.FromAt) throw KegValidation.Invalid("at", "Cannot be before the keg was put on the tap.");
        }

        AssignmentDto? ended = null, endedElsewhere = null;
        if (here is not null)
        {
            var before = RowMapper<TapAssignmentRow>.ToJson(here);
            here.ToAt = at;
            scope.Record("tap_assignment", here.Id, AuditActions.Update, before, RowMapper<TapAssignmentRow>.ToJson(here));
            await db.SaveChangesAsync(ct);
            ended = AssignmentDto.From(here);
        }
        if (elsewhere is not null)
        {
            var before = RowMapper<TapAssignmentRow>.ToJson(elsewhere);
            elsewhere.ToAt = at;
            scope.Record("tap_assignment", elsewhere.Id, AuditActions.Update, before, RowMapper<TapAssignmentRow>.ToJson(elsewhere));
            await db.SaveChangesAsync(ct);
            endedElsewhere = AssignmentDto.From(elsewhere);
        }

        var created = new TapAssignmentRow { Id = Guid.CreateVersion7(), TapId = tap.Id, KegFillId = fill.Id, FromAt = at };
        db.TapAssignments.Add(created);
        scope.Record("tap_assignment", created.Id, AuditActions.Create, null, RowMapper<TapAssignmentRow>.ToJson(created));
        await db.SaveChangesAsync(ct);

        // The first queue item is fulfilled when this keg is its beer (K9).
        var queue = await db.TapQueueItems.Where(x => x.TapId == tap.Id).ToListAsync(ct);
        var consumed = TapRules.FulfilledItem(queue, fill.BrewId, fill.Id);
        if (consumed is { } itemId) await support.RemoveQueueItemsAsync(scope, queue.Where(q => q.Id == itemId), ct);

        return new AssignResult(ended, AssignmentDto.From(created), endedElsewhere, consumed);
    }
}

public sealed class ClearTapHandler(BrewTrackDb db, TapSupport support) : ICommandHandler<ClearTapCommand, ClearResult>
{
    public async Task<ClearResult> HandleAsync(ClearTapCommand command, CommandScope scope, CancellationToken ct)
    {
        var tap = await support.RequireTapAsync(command.TapId, ct);
        var open = await db.TapAssignments.FirstOrDefaultAsync(x => x.TapId == tap.Id && x.ToAt == null, ct);
        if (open is null) return new ClearResult(null);

        var at = RowJson.Micro(command.At ?? scope.At);
        if (at < open.FromAt) throw KegValidation.Invalid("at", "Cannot be before the keg was put on the tap.");
        var before = RowMapper<TapAssignmentRow>.ToJson(open);
        open.ToAt = at;
        scope.Record("tap_assignment", open.Id, AuditActions.Update, before, RowMapper<TapAssignmentRow>.ToJson(open));
        await db.SaveChangesAsync(ct);
        return new ClearResult(AssignmentDto.From(open));
    }
}

// ---- Queue handlers -------------------------------------------------------------------------------------------

public sealed class AddQueueItemHandler(BrewTrackDb db, TapSupport support, BrewSupport brews) : ICommandHandler<AddQueueItemCommand, QueueItemDto>
{
    public async Task<QueueItemDto> HandleAsync(AddQueueItemCommand command, CommandScope scope, CancellationToken ct)
    {
        var tap = await support.RequireActiveTapAsync(command.TapId, ct);
        await brews.RequireBrewAsync(command.BrewId, ct);
        await support.CheckFillMatchesBrewAsync(command.KegFillId, command.BrewId, ct);

        var existing = await db.TapQueueItems.Where(x => x.TapId == tap.Id).ToListAsync(ct);
        var row = new TapQueueItemRow
        {
            Id = Guid.CreateVersion7(), TapId = tap.Id, BrewId = command.BrewId, KegFillId = command.KegFillId,
            IndicativeDate = command.IndicativeDate, Notes = KegValidation.Blank(command.Notes),
            SortOrder = (existing.Count == 0 ? 0 : existing.Max(x => x.SortOrder)) + 1,
        };
        db.TapQueueItems.Add(row);
        scope.Record("tap_queue_item", row.Id, AuditActions.Create, null, RowMapper<TapQueueItemRow>.ToJson(row));
        await db.SaveChangesAsync(ct);

        if (command.Position is { } position)
        {
            var order = TapRules.InsertAt(existing.OrderBy(x => x.SortOrder).Select(x => x.Id).ToList(), row.Id, position);
            await support.RenumberQueueAsync(scope, tap.Id, order, ct);
        }
        return await support.QueueDtoAsync(row, ct);
    }
}

public sealed class UpdateQueueItemHandler(BrewTrackDb db, TapSupport support) : ICommandHandler<UpdateQueueItemCommand, QueueItemDto>
{
    public async Task<QueueItemDto> HandleAsync(UpdateQueueItemCommand command, CommandScope scope, CancellationToken ct)
    {
        var row = await db.TapQueueItems.FirstOrDefaultAsync(x => x.Id == command.Id, ct)
            ?? throw AppException.NotFound("There is no queue item with that id.");
        var current = await support.QueueDtoAsync(row, ct);
        BrewSupport.CheckVersion(command.Version, row.Version, "queue item", () => current);
        await support.CheckFillMatchesBrewAsync(command.KegFillId, row.BrewId, ct);

        var before = RowMapper<TapQueueItemRow>.ToJson(row);
        row.KegFillId = command.KegFillId;
        row.IndicativeDate = command.IndicativeDate;
        row.Notes = KegValidation.Blank(command.Notes);
        if (command.TapId is { } tapId && tapId != row.TapId)
        {
            // Moving to another tap's queue puts it at the end. The old queue keeps its numbers, gaps do not matter.
            await support.RequireActiveTapAsync(tapId, ct);
            var last = await db.TapQueueItems.Where(x => x.TapId == tapId).MaxAsync(x => (int?)x.SortOrder, ct) ?? 0;
            row.TapId = tapId;
            row.SortOrder = last + 1;
        }
        if (System.Text.Json.Nodes.JsonNode.DeepEquals(before, RowMapper<TapQueueItemRow>.ToJson(row))) return current;

        scope.Record("tap_queue_item", row.Id, AuditActions.Update, before, RowMapper<TapQueueItemRow>.ToJson(row));
        await db.SaveChangesAsync(ct);
        return await support.QueueDtoAsync(row, ct);
    }
}

public sealed class ReorderQueueHandler(BrewTrackDb db, TapSupport support) : ICommandHandler<ReorderQueueCommand, IReadOnlyList<QueueItemDto>>
{
    public async Task<IReadOnlyList<QueueItemDto>> HandleAsync(ReorderQueueCommand command, CommandScope scope, CancellationToken ct)
    {
        var tap = await support.RequireTapAsync(command.TapId, ct);
        var items = await db.TapQueueItems.Where(x => x.TapId == tap.Id).ToListAsync(ct);
        if (!TapRules.IsCompleteOrder(items.Select(x => x.Id).ToList(), command.ItemIds))
            throw KegValidation.Invalid("itemIds", "Must list every queue item of this tap exactly once.");

        await support.RenumberQueueAsync(scope, tap.Id, command.ItemIds, ct);
        return await support.QueueDtosAsync(items, ct);
    }
}

public sealed class RemoveQueueItemHandler(BrewTrackDb db, TapSupport support) : ICommandHandler<RemoveQueueItemCommand, QueueItemDto>
{
    public async Task<QueueItemDto> HandleAsync(RemoveQueueItemCommand command, CommandScope scope, CancellationToken ct)
    {
        var row = await db.TapQueueItems.FirstOrDefaultAsync(x => x.Id == command.Id, ct)
            ?? throw AppException.NotFound("There is no queue item with that id.");
        var dto = await support.QueueDtoAsync(row, ct);
        BrewSupport.CheckVersion(command.Version, row.Version, "queue item", () => dto);
        await support.RemoveQueueItemsAsync(scope, [row], ct);
        return dto;
    }
}
