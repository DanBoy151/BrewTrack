using BrewTrack.Api.Platform.Commands;
using Microsoft.AspNetCore.Mvc;

namespace BrewTrack.Api.Ingredients;

/// <summary>The ingredient dashboard endpoints (API Outline, section 11c). Handlers are thin.</summary>
public static class IngredientEndpoints
{
    private const string CommandIdHeader = "X-Command-Id";

    public static IEndpointRouteBuilder MapIngredients(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/ingredients").WithTags("Ingredients");

        api.MapGet("/report", async (int? year, IngredientReader reader, CancellationToken ct) => TypedResults.Ok(await reader.ReportAsync(year, ct)))
            .WithName("ingredients_report");

        api.MapGet("/lines", async (string category, string @ref, int? year, IngredientReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.LinesAsync(category, @ref, year, ct)))
            .WithName("ingredients_lines")
            .ProducesProblem(StatusCodes.Status400BadRequest);

        api.MapGet("/needs-grouping", async (IngredientReader reader, CancellationToken ct) => TypedResults.Ok(await reader.NeedsGroupingAsync(ct)))
            .WithName("ingredients_needs_grouping");

        api.MapGet("/charts", async (int? year, IngredientReader reader, CancellationToken ct) => TypedResults.Ok(await reader.ChartsAsync(year, ct)))
            .WithName("ingredients_charts");

        api.MapPost("/rederive", async (IngredientReader reader, CancellationToken ct) => TypedResults.Ok(await reader.RederiveAsync(ct)))
            .WithName("ingredients_rederive");

        api.MapGet("/groups", async (string? category, IngredientReader reader, CancellationToken ct) => TypedResults.Ok(await reader.GroupsAsync(category, ct)))
            .WithName("ingredient_groups_list");

        api.MapPost("/groups", async (GroupRequest b, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Created("/api/ingredients/groups", await executor.ExecuteAsync<CreateGroupCommand, GroupDto>(new CreateGroupCommand(b.Category, b.Name), commandId, ct)))
            .WithName("ingredient_groups_create")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPut("/groups/{id:guid}", async (Guid id, RenameGroupRequest b, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RenameGroupCommand, GroupDto>(new RenameGroupCommand(id, b.Name, b.Version), commandId, ct)))
            .WithName("ingredient_groups_rename")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapDelete("/groups/{id:guid}", async (Guid id, string version, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<DeleteGroupCommand, GroupDto>(new DeleteGroupCommand(id, version), commandId, ct)))
            .WithName("ingredient_groups_delete")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/groups/{id:guid}/merge", async (Guid id, MergeGroupsRequest b, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<MergeGroupsCommand, GroupDto>(new MergeGroupsCommand(id, b.TargetId), commandId, ct)))
            .WithName("ingredient_groups_merge")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost("/aliases", async (AssignAliasRequest b, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<AssignAliasCommand, GroupDto>(new AssignAliasCommand(b.Category, b.Name, b.GroupId), commandId, ct)))
            .WithName("ingredient_aliases_assign")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapDelete("/aliases/{id:guid}", async (Guid id, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<UnassignAliasCommand, GroupDto>(new UnassignAliasCommand(id), commandId, ct)))
            .WithName("ingredient_aliases_unassign")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
