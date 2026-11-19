using BrewTrack.Api.Platform.Commands;
using Microsoft.AspNetCore.Mvc;

namespace BrewTrack.Api.Brews;

/// <summary>The Brews endpoints (API Outline, section 5). Handlers are thin: they build a command and run it through the pipeline.</summary>
public static class BrewEndpoints
{
    private const string CommandIdHeader = "X-Command-Id";

    public static IEndpointRouteBuilder MapBrews(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").WithTags("Brews");

        api.MapGet("/calendar", async (DateOnly from, DateOnly to, bool? includeRetired, BrewReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.GetCalendarAsync(from, to, includeRetired ?? false, ct)))
            .WithName("calendar_get")
            .ProducesProblem(StatusCodes.Status400BadRequest);

        MapFermenters(api);
        MapBrewRoutes(api);
        return app;
    }

    private static void MapFermenters(RouteGroupBuilder api)
    {
        api.MapGet("/fermenters", async (bool? includeRetired, BrewReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.ListFermentersAsync(includeRetired ?? false, ct)))
            .WithName("fermenters_list");

        api.MapPost("/fermenters", async (
                FermenterRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId,
                CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Created("/api/fermenters", await executor.ExecuteAsync<CreateFermenterCommand, FermenterDto>(
                    new CreateFermenterCommand(body.Name, body.Type, body.CapacityL, body.PressureCapable, body.TempControlled, body.Notes),
                    commandId, ct)))
            .WithName("fermenters_create")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // Registered before {id} so "order" is never read as an id.
        api.MapPut("/fermenters/order", async (
                ReorderRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId,
                CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<ReorderFermentersCommand, IReadOnlyList<FermenterDto>>(
                    new ReorderFermentersCommand(body.Ids), commandId, ct)))
            .WithName("fermenters_reorder")
            .ProducesProblem(StatusCodes.Status400BadRequest);

        api.MapGet("/fermenters/{id:guid}", async (Guid id, BrewReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.GetFermenterAsync(id, ct)))
            .WithName("fermenters_get")
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPut("/fermenters/{id:guid}", async (
                Guid id, FermenterUpdateRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId,
                CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<UpdateFermenterCommand, FermenterDto>(
                    new UpdateFermenterCommand(id, body.Name, body.Type, body.CapacityL, body.PressureCapable,
                        body.TempControlled, body.Notes, body.Version), commandId, ct)))
            .WithName("fermenters_update")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/fermenters/{id:guid}/retire", async (
                Guid id, VersionRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId,
                CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RetireFermenterCommand, FermenterDto>(
                    new RetireFermenterCommand(id, body.Version), commandId, ct)))
            .WithName("fermenters_retire")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/fermenters/{id:guid}/restore", async (
                Guid id, VersionRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId,
                CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RestoreFermenterCommand, FermenterDto>(
                    new RestoreFermenterCommand(id, body.Version), commandId, ct)))
            .WithName("fermenters_restore")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static void MapBrewRoutes(RouteGroupBuilder api)
    {
        api.MapGet("/brews", async (
                DateOnly? from, DateOnly? to, bool? unscheduled, string? q, bool? includeDeleted,
                BrewReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.ListBrewsAsync(from, to, unscheduled ?? false, q, includeDeleted ?? false, ct)))
            .WithName("brews_list");

        api.MapPost("/brews", async (
                BrewCreateRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId,
                CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Created("/api/brews", await executor.ExecuteAsync<CreateBrewCommand, BrewDto>(
                    new CreateBrewCommand(body.Name, body.Style, body.Colour, body.VolumeL, body.Notes,
                        body.FermenterId, body.StartWeek, body.DurationWeeks, body.BfBatchId, body.BfRecipeId), commandId, ct)))
            .WithName("brews_create")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapGet("/brews/{id:guid}", async (Guid id, BrewReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.GetBrewAsync(id, ct)))
            .WithName("brews_get")
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPut("/brews/{id:guid}", async (
                Guid id, BrewUpdateRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId,
                CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<UpdateBrewCommand, BrewDto>(
                    new UpdateBrewCommand(id, body.Name, body.Style, body.Colour, body.VolumeL, body.Notes,
                        body.FermenterId, body.StartWeek, body.DurationWeeks, body.Version, body.BfBatchId, body.BfRecipeId), commandId, ct)))
            .WithName("brews_update")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/brews/{id:guid}/move", async (
                Guid id, BrewMoveRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId,
                CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<MoveBrewCommand, BrewDto>(
                    new MoveBrewCommand(id, body.FermenterId, body.StartWeek, body.Version), commandId, ct)))
            .WithName("brews_move")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/brews/{id:guid}/resize", async (
                Guid id, BrewResizeRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId,
                CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<ResizeBrewCommand, BrewDto>(
                    new ResizeBrewCommand(id, body.StartWeek, body.DurationWeeks, body.Version), commandId, ct)))
            .WithName("brews_resize")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/brews/{id:guid}/unschedule", async (
                Guid id, VersionRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId,
                CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<UnscheduleBrewCommand, BrewDto>(
                    new UnscheduleBrewCommand(id, body.Version), commandId, ct)))
            .WithName("brews_unschedule")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/brews/{id:guid}/duplicate", async (
                Guid id, [FromHeader(Name = CommandIdHeader)] Guid? commandId,
                CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Created("/api/brews", await executor.ExecuteAsync<DuplicateBrewCommand, BrewDto>(
                    new DuplicateBrewCommand(id), commandId, ct)))
            .WithName("brews_duplicate")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapDelete("/brews/{id:guid}", async (
                Guid id, string version, bool? force, [FromHeader(Name = CommandIdHeader)] Guid? commandId,
                CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<DeleteBrewCommand, BrewDto>(
                    new DeleteBrewCommand(id, version, force ?? false), commandId, ct)))
            .WithName("brews_delete")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/brews/{id:guid}/restore", async (
                Guid id, VersionRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId,
                CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RestoreBrewCommand, BrewDto>(
                    new RestoreBrewCommand(id, body.Version), commandId, ct)))
            .WithName("brews_restore")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }
}
