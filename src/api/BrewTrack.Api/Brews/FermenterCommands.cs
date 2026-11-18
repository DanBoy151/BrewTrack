using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Brews;

public sealed record CreateFermenterCommand(
    string Name, string Type, decimal CapacityL, bool PressureCapable, bool TempControlled, string? Notes)
    : ICommand<FermenterDto>;

public sealed record UpdateFermenterCommand(
    Guid Id, string Name, string Type, decimal CapacityL, bool PressureCapable, bool TempControlled, string? Notes, string Version)
    : ICommand<FermenterDto>;

public sealed record ReorderFermentersCommand(IReadOnlyList<Guid> Ids) : ICommand<IReadOnlyList<FermenterDto>>;

public sealed record RetireFermenterCommand(Guid Id, string Version) : ICommand<FermenterDto>;

public sealed record RestoreFermenterCommand(Guid Id, string Version) : ICommand<FermenterDto>;

/// <summary>Field rules shared by create and update.</summary>
public static class FermenterValidation
{
    public const int MaxName = 80;
    public const int MaxType = 40;
    public const decimal MaxCapacity = 99999.99m;

    public static Dictionary<string, string[]> Check(string? name, string? type, decimal capacityL, string? notes)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(name)) errors["name"] = ["Name is required."];
        else if (name.Trim().Length > MaxName) errors["name"] = [$"Name must be {MaxName} characters or fewer."];
        if (string.IsNullOrWhiteSpace(type)) errors["type"] = ["Type is required."];
        else if (type.Trim().Length > MaxType) errors["type"] = [$"Type must be {MaxType} characters or fewer."];
        if (capacityL <= 0 || capacityL > MaxCapacity) errors["capacityL"] = ["Capacity must be more than 0 litres."];
        if (notes is { Length: > 2000 }) errors["notes"] = ["Notes must be 2000 characters or fewer."];
        return errors;
    }
}

public sealed class CreateFermenterValidator : IValidator<CreateFermenterCommand>
{
    public IReadOnlyDictionary<string, string[]> Validate(CreateFermenterCommand c) =>
        FermenterValidation.Check(c.Name, c.Type, c.CapacityL, c.Notes);
}

public sealed class UpdateFermenterValidator : IValidator<UpdateFermenterCommand>
{
    public IReadOnlyDictionary<string, string[]> Validate(UpdateFermenterCommand c)
    {
        var errors = FermenterValidation.Check(c.Name, c.Type, c.CapacityL, c.Notes);
        if (string.IsNullOrWhiteSpace(c.Version)) errors["version"] = ["Version is required."];
        return errors;
    }
}

public sealed class ReorderFermentersValidator : IValidator<ReorderFermentersCommand>
{
    public IReadOnlyDictionary<string, string[]> Validate(ReorderFermentersCommand c)
    {
        var errors = new Dictionary<string, string[]>();
        if (c.Ids is null || c.Ids.Count == 0) errors["ids"] = ["Give the complete ordered list of fermenter ids."];
        else if (c.Ids.Distinct().Count() != c.Ids.Count) errors["ids"] = ["An id is listed twice."];
        return errors;
    }
}

public sealed class VersionedFermenterValidator : IValidator<RetireFermenterCommand>, IValidator<RestoreFermenterCommand>
{
    public IReadOnlyDictionary<string, string[]> Validate(RetireFermenterCommand c) => Check(c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(RestoreFermenterCommand c) => Check(c.Version);

    private static Dictionary<string, string[]> Check(string? version) =>
        string.IsNullOrWhiteSpace(version) ? new() { ["version"] = ["Version is required."] } : new();
}

public sealed class CreateFermenterHandler(BrewTrackDb db, BrewSupport support)
    : ICommandHandler<CreateFermenterCommand, FermenterDto>
{
    public async Task<FermenterDto> HandleAsync(CreateFermenterCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var name = command.Name.Trim();
        if (await support.FermenterNameTakenAsync(name, null, cancellationToken)) throw BrewSupport.NameTaken(name);

        var last = await db.Fermenters.MaxAsync(x => (int?)x.SortOrder, cancellationToken) ?? -1;
        var at = RowJson.Micro(scope.At);
        var row = new FermenterRow
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            Type = command.Type.Trim(),
            CapacityL = Math.Round(command.CapacityL, 2),
            PressureCapable = command.PressureCapable,
            TempControlled = command.TempControlled,
            Notes = string.IsNullOrWhiteSpace(command.Notes) ? null : command.Notes.Trim(),
            SortOrder = last + 1,
            CreatedAt = at,
            UpdatedAt = at,
        };
        db.Fermenters.Add(row);
        scope.Record("fermenter", row.Id, AuditActions.Create, null, RowJson.Fermenter(row));
        await db.SaveChangesAsync(cancellationToken);
        return FermenterDto.From(row);
    }
}

public sealed class UpdateFermenterHandler(BrewTrackDb db, BrewSupport support)
    : ICommandHandler<UpdateFermenterCommand, FermenterDto>
{
    public async Task<FermenterDto> HandleAsync(UpdateFermenterCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireFermenterAsync(command.Id, cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "fermenter", () => FermenterDto.From(row));

        var name = command.Name.Trim();
        if (row.RetiredAt is null && await support.FermenterNameTakenAsync(name, row.Id, cancellationToken))
            throw BrewSupport.NameTaken(name);

        var before = RowJson.Fermenter(row);
        row.Name = name;
        row.Type = command.Type.Trim();
        row.CapacityL = Math.Round(command.CapacityL, 2);
        row.PressureCapable = command.PressureCapable;
        row.TempControlled = command.TempControlled;
        row.Notes = string.IsNullOrWhiteSpace(command.Notes) ? null : command.Notes.Trim();
        var after = RowJson.Fermenter(row);
        if (JsonEquals(before, after)) return FermenterDto.From(row);   // nothing changed, so no audit row and no new version

        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("fermenter", row.Id, AuditActions.Update, before, RowJson.Fermenter(row));
        await db.SaveChangesAsync(cancellationToken);
        return FermenterDto.From(row);
    }

    private static bool JsonEquals(System.Text.Json.Nodes.JsonNode a, System.Text.Json.Nodes.JsonNode b) =>
        System.Text.Json.Nodes.JsonNode.DeepEquals(a, b);
}

public sealed class RetireFermenterHandler(BrewTrackDb db, BrewSupport support)
    : ICommandHandler<RetireFermenterCommand, FermenterDto>
{
    public async Task<FermenterDto> HandleAsync(RetireFermenterCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireFermenterAsync(command.Id, cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "fermenter", () => FermenterDto.From(row));
        if (row.RetiredAt is not null)
        {
            throw AppException.Conflict("FERMENTER_RETIRED", "Fermenter is already retired", $"{row.Name} is already retired.");
        }

        // Brews planned after today stay where they are. The user is told, so they can move them.
        var today = await support.CurrentMondayAsync(cancellationToken);
        var future = await db.Brews.AsNoTracking()
            .Where(x => x.DeletedAt == null && x.FermenterId == row.Id && x.StartWeek != null)
            .ToListAsync(cancellationToken);
        var futureIds = future.Where(b => b.Slot!.Value.EndWeek > today).Select(b => b.Id).ToList();
        if (futureIds.Count > 0)
        {
            scope.Warn(new Warning("FERMENTER_HAS_FUTURE_BREWS",
                $"{row.Name} still has {futureIds.Count} planned brew{(futureIds.Count == 1 ? "" : "s")}. They stay in place.",
                "fermenter", row.Id, futureIds));
        }

        var before = RowJson.Fermenter(row);
        row.RetiredAt = RowJson.Micro(scope.At);
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("fermenter", row.Id, AuditActions.Retire, before, RowJson.Fermenter(row));
        await db.SaveChangesAsync(cancellationToken);
        return FermenterDto.From(row);
    }
}

public sealed class RestoreFermenterHandler(BrewTrackDb db, BrewSupport support)
    : ICommandHandler<RestoreFermenterCommand, FermenterDto>
{
    public async Task<FermenterDto> HandleAsync(RestoreFermenterCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireFermenterAsync(command.Id, cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "fermenter", () => FermenterDto.From(row));
        if (row.RetiredAt is null) return FermenterDto.From(row);   // already active, nothing to do
        if (await support.FermenterNameTakenAsync(row.Name, row.Id, cancellationToken)) throw BrewSupport.NameTaken(row.Name);

        var before = RowJson.Fermenter(row);
        row.RetiredAt = null;
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("fermenter", row.Id, AuditActions.Restore, before, RowJson.Fermenter(row));
        await db.SaveChangesAsync(cancellationToken);
        return FermenterDto.From(row);
    }
}

public sealed class ReorderFermentersHandler(BrewTrackDb db)
    : ICommandHandler<ReorderFermentersCommand, IReadOnlyList<FermenterDto>>
{
    public async Task<IReadOnlyList<FermenterDto>> HandleAsync(
        ReorderFermentersCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var active = await db.Fermenters.Where(x => x.RetiredAt == null).ToListAsync(cancellationToken);
        var byId = active.ToDictionary(x => x.Id);
        var unknown = command.Ids.Where(id => !byId.ContainsKey(id)).ToList();
        if (unknown.Count > 0 || command.Ids.Count != active.Count)
        {
            throw new AppException("VALIDATION_FAILED", 400, "Validation failed",
                "The list must contain every active fermenter exactly once.",
                new Dictionary<string, string[]> { ["ids"] = ["Must list every active fermenter exactly once."] });
        }

        // Retired fermenters sort after the active ones, keeping their relative order.
        for (var position = 0; position < command.Ids.Count; position++)
        {
            var row = byId[command.Ids[position]];
            if (row.SortOrder == position) continue;
            var before = RowJson.Fermenter(row);
            row.SortOrder = position;
            row.UpdatedAt = RowJson.Micro(scope.At);
            scope.Record("fermenter", row.Id, AuditActions.Update, before, RowJson.Fermenter(row));
        }
        await db.SaveChangesAsync(cancellationToken);

        return command.Ids.Select(id => FermenterDto.From(byId[id])).ToList();
    }
}
