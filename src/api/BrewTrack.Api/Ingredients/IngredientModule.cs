using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Export;
using BrewTrack.Api.Platform.Rows;
using BrewTrack.Api.Platform.Undo;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Ingredients;

/// <summary>Everything stage 5 registers: the reader, the group and name commands, their undo, and the export of the groups.</summary>
public static class IngredientModule
{
    public static IServiceCollection AddIngredients(this IServiceCollection services)
    {
        services.AddScoped<IngredientSupport>();
        services.AddScoped<IngredientReader>();
        services.AddScoped<IngredientValidators>();
        foreach (var command in new[]
        {
            typeof(CreateGroupCommand), typeof(RenameGroupCommand), typeof(DeleteGroupCommand), typeof(MergeGroupsCommand),
            typeof(AssignAliasCommand), typeof(UnassignAliasCommand),
        })
            services.AddScoped(typeof(IValidator<>).MakeGenericType(command), sp => sp.GetRequiredService<IngredientValidators>());

        services.AddScoped<ICommandHandler<CreateGroupCommand, GroupDto>, CreateGroupHandler>();
        services.AddScoped<ICommandHandler<RenameGroupCommand, GroupDto>, RenameGroupHandler>();
        services.AddScoped<ICommandHandler<DeleteGroupCommand, GroupDto>, DeleteGroupHandler>();
        services.AddScoped<ICommandHandler<MergeGroupsCommand, GroupDto>, MergeGroupsHandler>();
        services.AddScoped<ICommandHandler<AssignAliasCommand, GroupDto>, AssignAliasHandler>();
        services.AddScoped<ICommandHandler<UnassignAliasCommand, GroupDto>, UnassignAliasHandler>();

        AddUndo(services, new RowUndoSpec<IngredientGroupRow>("ingredient_group", r => r.Name, null, async (db, record) =>
            record.Before is null && await db.IngredientAliases.AnyAsync(x => x.GroupId == record.EntityId)
                ? "Names have been assigned to this group since." : null));
        AddUndo(services, new RowUndoSpec<IngredientAliasRow>("ingredient_alias", r => $"The group for {r.Key}", null, async (db, record) =>
        {
            // Only putting a removed name back needs checking. Moving a name back (undoing a merge) is covered by the group that is
            // restored in the same command, and the generic check has already refused it if the name was changed since.
            if (record.After is not null || record.Before is not { } node) return null;
            var group = Guid.Parse(node["group_id"]!.GetValue<string>());
            if (!await db.IngredientGroups.AnyAsync(x => x.Id == group)) return "The group it was in no longer exists.";
            var category = node["category"]!.GetValue<string>();
            var key = node["key"]!.GetValue<string>();
            return await db.IngredientAliases.AnyAsync(x => x.Category == category && x.Key == key) ? "That name has been assigned again since." : null;
        }));

        // The group first, because an import inserts in this order. The usage rows are derived from the snapshots and are not exported.
        services.AddSingleton<IExportTable>(new RowExportTable<IngredientGroupRow>("ingredient_group", q => q.OrderBy(x => x.Category).ThenBy(x => x.Name).ThenBy(x => x.Id),
            (row, label, problems) =>
            {
                var category = row["category"]!.GetValue<string>();
                if (!IngredientCategories.All.Contains(category)) problems.Add($"{label} has an unknown category.");
            }));
        services.AddSingleton<IExportTable>(new RowExportTable<IngredientAliasRow>("ingredient_alias", q => q.OrderBy(x => x.Category).ThenBy(x => x.Key).ThenBy(x => x.Id),
            (row, label, problems) =>
            {
                var category = row["category"]!.GetValue<string>();
                if (!IngredientCategories.All.Contains(category)) problems.Add($"{label} has an unknown category.");
            },
            (rows, problems) =>
            {
                var seen = new HashSet<string>();
                foreach (var node in rows)
                {
                    if (node is System.Text.Json.Nodes.JsonObject r && !seen.Add($"{r["category"]}|{r["key"]}"))
                        problems.Add($"ingredient_alias: {r["key"]} is assigned twice.");
                }
            }));
        return services;
    }

    private static void AddUndo<T>(IServiceCollection services, RowUndoSpec<T> spec) where T : class, IRow, new() =>
        services.AddScoped<IEntityUndoHandler>(sp => new RowUndoHandler<T>(sp.GetRequiredService<BrewTrackDb>(), spec));
}
