using System.Globalization;
using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Rows;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Ingredients;

// ---- Commands -------------------------------------------------------------------------------------------------

public sealed record CreateGroupCommand(string Category, string Name) : ICommand<GroupDto>;

public sealed record RenameGroupCommand(Guid Id, string Name, string Version) : ICommand<GroupDto>;

/// <summary>Deletes a group that has no names assigned. Merge it into another first if it has.</summary>
public sealed record DeleteGroupCommand(Guid Id, string Version) : ICommand<GroupDto>;

/// <summary>Moves every name in the source group to the target group and removes the source (same category).</summary>
public sealed record MergeGroupsCommand(Guid SourceId, Guid TargetId) : ICommand<GroupDto>;

/// <summary>
/// Assigns a name to a group. With no group the name gets a group of its own, named as it is written (or the existing group of
/// that name). The name is normalised first, so every spelling that normalises the same way is assigned together.
/// </summary>
public sealed record AssignAliasCommand(string Category, string Name, Guid? GroupId) : ICommand<GroupDto>;

public sealed record UnassignAliasCommand(Guid Id) : ICommand<GroupDto>;

// ---- Validation -----------------------------------------------------------------------------------------------

public sealed class IngredientValidators :
    IValidator<CreateGroupCommand>, IValidator<RenameGroupCommand>, IValidator<DeleteGroupCommand>, IValidator<MergeGroupsCommand>,
    IValidator<AssignAliasCommand>, IValidator<UnassignAliasCommand>
{
    public const int MaxName = 120;

    public IReadOnlyDictionary<string, string[]> Validate(CreateGroupCommand c) => Check(c.Category, c.Name);

    public IReadOnlyDictionary<string, string[]> Validate(RenameGroupCommand c) => Check(null, c.Name);

    public IReadOnlyDictionary<string, string[]> Validate(DeleteGroupCommand c) => None;

    public IReadOnlyDictionary<string, string[]> Validate(MergeGroupsCommand c) =>
        c.SourceId == c.TargetId ? new Dictionary<string, string[]> { ["targetId"] = ["Choose a different group to merge into."] } : None;

    public IReadOnlyDictionary<string, string[]> Validate(AssignAliasCommand c) => Check(c.Category, c.Name);

    public IReadOnlyDictionary<string, string[]> Validate(UnassignAliasCommand c) => None;

    private static readonly Dictionary<string, string[]> None = [];

    private static Dictionary<string, string[]> Check(string? category, string? name)
    {
        var errors = new Dictionary<string, string[]>();
        if (category is not null && !IngredientCategories.All.Contains(category)) errors["category"] = [$"Must be one of: {string.Join(", ", IngredientCategories.All)}."];
        if (string.IsNullOrWhiteSpace(name)) errors["name"] = ["A name is required."];
        else if (name.Trim().Length > MaxName) errors["name"] = [$"Must be {MaxName} characters or fewer."];
        return errors;
    }
}

// ---- Support --------------------------------------------------------------------------------------------------

public sealed class IngredientSupport(BrewTrackDb db)
{
    public async Task<IngredientGroupRow> RequireGroupAsync(Guid id, CancellationToken ct) =>
        await db.IngredientGroups.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("That group does not exist.");

    public async Task CheckVersionAsync(string supplied, IngredientGroupRow row, CancellationToken ct)
    {
        if (supplied == row.Version.ToString(CultureInfo.InvariantCulture)) return;
        var current = await DtoAsync(row, ct);
        Brews.BrewSupport.CheckVersion(supplied, row.Version, "group", () => current);
    }

    public async Task EnsureNameFreeAsync(string category, string name, Guid? except, CancellationToken ct)
    {
        var key = IngredientRules.NormaliseName(name);
        var others = await db.IngredientGroups.AsNoTracking().Where(x => x.Category == category && x.Id != except).Select(x => x.Name).ToListAsync(ct);
        if (others.Any(o => IngredientRules.NormaliseName(o) == key))
        {
            throw AppException.Conflict("GROUP_EXISTS", "A group with that name exists", $"There is already a {category} group called {name.Trim()}.",
                new Dictionary<string, string[]> { ["name"] = ["Already used by another group."] });
        }
    }

    public async Task<GroupDto> DtoAsync(IngredientGroupRow group, CancellationToken ct)
    {
        var aliases = await db.IngredientAliases.AsNoTracking().Where(x => x.GroupId == group.Id).OrderBy(x => x.Key).ToListAsync(ct);
        return GroupDto.From(group, aliases.Select(a => new AliasDto(a.Id, a.Key, a.Version.ToString(CultureInfo.InvariantCulture))).ToList());
    }
}

// ---- Handlers -------------------------------------------------------------------------------------------------

public sealed class CreateGroupHandler(BrewTrackDb db, IngredientSupport support) : ICommandHandler<CreateGroupCommand, GroupDto>
{
    public async Task<GroupDto> HandleAsync(CreateGroupCommand command, CommandScope scope, CancellationToken ct)
    {
        await support.EnsureNameFreeAsync(command.Category, command.Name, null, ct);
        var at = RowJson.Micro(scope.At);
        var row = new IngredientGroupRow { Id = Guid.CreateVersion7(), Category = command.Category, Name = command.Name.Trim(), CreatedAt = at, UpdatedAt = at };
        db.IngredientGroups.Add(row);
        scope.Record("ingredient_group", row.Id, AuditActions.Create, null, RowMapper<IngredientGroupRow>.ToJson(row));
        await db.SaveChangesAsync(ct);
        return await support.DtoAsync(row, ct);
    }
}

public sealed class RenameGroupHandler(BrewTrackDb db, IngredientSupport support) : ICommandHandler<RenameGroupCommand, GroupDto>
{
    public async Task<GroupDto> HandleAsync(RenameGroupCommand command, CommandScope scope, CancellationToken ct)
    {
        var row = await support.RequireGroupAsync(command.Id, ct);
        await support.CheckVersionAsync(command.Version, row, ct);
        await support.EnsureNameFreeAsync(row.Category, command.Name, row.Id, ct);
        var before = RowMapper<IngredientGroupRow>.ToJson(row);
        row.Name = command.Name.Trim();
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("ingredient_group", row.Id, AuditActions.Update, before, RowMapper<IngredientGroupRow>.ToJson(row));
        await db.SaveChangesAsync(ct);
        return await support.DtoAsync(row, ct);
    }
}

public sealed class DeleteGroupHandler(BrewTrackDb db, IngredientSupport support) : ICommandHandler<DeleteGroupCommand, GroupDto>
{
    public async Task<GroupDto> HandleAsync(DeleteGroupCommand command, CommandScope scope, CancellationToken ct)
    {
        var row = await support.RequireGroupAsync(command.Id, ct);
        await support.CheckVersionAsync(command.Version, row, ct);
        if (await db.IngredientAliases.AnyAsync(x => x.GroupId == row.Id, ct))
            throw AppException.Conflict("GROUP_HAS_NAMES", "The group still has names", "Merge this group into another, or remove its names, before deleting it.");
        var dto = await support.DtoAsync(row, ct);
        scope.Record("ingredient_group", row.Id, AuditActions.Delete, RowMapper<IngredientGroupRow>.ToJson(row), null);
        db.IngredientGroups.Remove(row);
        await db.SaveChangesAsync(ct);
        return dto;
    }
}

public sealed class MergeGroupsHandler(BrewTrackDb db, IngredientSupport support) : ICommandHandler<MergeGroupsCommand, GroupDto>
{
    public async Task<GroupDto> HandleAsync(MergeGroupsCommand command, CommandScope scope, CancellationToken ct)
    {
        var source = await support.RequireGroupAsync(command.SourceId, ct);
        var target = await support.RequireGroupAsync(command.TargetId, ct);
        if (source.Category != target.Category)
            throw AppException.Validation(new Dictionary<string, string[]> { ["targetId"] = ["Groups can only be merged within the same category."] });

        // The names move first and the emptied group goes last, so undo (which runs backwards) brings the group back before its names.
        var at = RowJson.Micro(scope.At);
        foreach (var alias in await db.IngredientAliases.Where(x => x.GroupId == source.Id).OrderBy(x => x.Key).ToListAsync(ct))
        {
            var before = RowMapper<IngredientAliasRow>.ToJson(alias);
            alias.GroupId = target.Id;
            alias.UpdatedAt = at;
            scope.Record("ingredient_alias", alias.Id, AuditActions.Update, before, RowMapper<IngredientAliasRow>.ToJson(alias));
        }
        await db.SaveChangesAsync(ct);
        scope.Record("ingredient_group", source.Id, AuditActions.Delete, RowMapper<IngredientGroupRow>.ToJson(source), null);
        db.IngredientGroups.Remove(source);
        await db.SaveChangesAsync(ct);
        return await support.DtoAsync(target, ct);
    }
}

public sealed class AssignAliasHandler(BrewTrackDb db, IngredientSupport support) : ICommandHandler<AssignAliasCommand, GroupDto>
{
    public async Task<GroupDto> HandleAsync(AssignAliasCommand command, CommandScope scope, CancellationToken ct)
    {
        var key = IngredientRules.NormaliseName(command.Name);
        var at = RowJson.Micro(scope.At);

        IngredientGroupRow group;
        if (command.GroupId is { } id)
        {
            group = await support.RequireGroupAsync(id, ct);
            if (group.Category != command.Category)
                throw AppException.Validation(new Dictionary<string, string[]> { ["groupId"] = ["That group is in a different category."] });
        }
        else
        {
            var groups = await db.IngredientGroups.Where(x => x.Category == command.Category).ToListAsync(ct);
            var existing = groups.FirstOrDefault(g => IngredientRules.NormaliseName(g.Name) == key);
            if (existing is null)
            {
                existing = new IngredientGroupRow { Id = Guid.CreateVersion7(), Category = command.Category, Name = command.Name.Trim(), CreatedAt = at, UpdatedAt = at };
                db.IngredientGroups.Add(existing);
                scope.Record("ingredient_group", existing.Id, AuditActions.Create, null, RowMapper<IngredientGroupRow>.ToJson(existing));
            }
            group = existing;
        }

        var alias = await db.IngredientAliases.FirstOrDefaultAsync(x => x.Category == command.Category && x.Key == key, ct);
        if (alias is null)
        {
            alias = new IngredientAliasRow { Id = Guid.CreateVersion7(), Category = command.Category, Key = key, GroupId = group.Id, CreatedAt = at, UpdatedAt = at };
            db.IngredientAliases.Add(alias);
            scope.Record("ingredient_alias", alias.Id, AuditActions.Create, null, RowMapper<IngredientAliasRow>.ToJson(alias));
        }
        else if (alias.GroupId != group.Id)
        {
            var before = RowMapper<IngredientAliasRow>.ToJson(alias);
            alias.GroupId = group.Id;
            alias.UpdatedAt = at;
            scope.Record("ingredient_alias", alias.Id, AuditActions.Update, before, RowMapper<IngredientAliasRow>.ToJson(alias));
        }
        await db.SaveChangesAsync(ct);
        return await support.DtoAsync(group, ct);
    }
}

public sealed class UnassignAliasHandler(BrewTrackDb db, IngredientSupport support) : ICommandHandler<UnassignAliasCommand, GroupDto>
{
    public async Task<GroupDto> HandleAsync(UnassignAliasCommand command, CommandScope scope, CancellationToken ct)
    {
        var alias = await db.IngredientAliases.FirstOrDefaultAsync(x => x.Id == command.Id, ct) ?? throw AppException.NotFound("That name is not assigned to a group.");
        var group = await support.RequireGroupAsync(alias.GroupId, ct);
        scope.Record("ingredient_alias", alias.Id, AuditActions.Delete, RowMapper<IngredientAliasRow>.ToJson(alias), null);
        db.IngredientAliases.Remove(alias);
        await db.SaveChangesAsync(ct);
        return await support.DtoAsync(group, ct);
    }
}
