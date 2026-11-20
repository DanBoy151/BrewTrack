using BrewTrack.Api.Brews;
using BrewTrack.Api.Platform.Commands;
using Microsoft.AspNetCore.Mvc;

namespace BrewTrack.Api.Taps;

/// <summary>The Taps endpoints (API Outline, section 7). Handlers are thin: they build a command and run it through the pipeline.</summary>
public static class TapEndpoints
{
    private const string CommandIdHeader = "X-Command-Id";

    public static IEndpointRouteBuilder MapTaps(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").WithTags("Taps");

        api.MapGet("/tap-board", async (bool? includeRetired, TapReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.GetBoardAsync(includeRetired ?? false, ct)))
            .WithName("tap_board_get");

        MapLookups(api, "tap-locations", "tap_locations", LookupKinds.Location);
        MapLookups(api, "tap-types", "tap_types", LookupKinds.Type);
        MapTapRoutes(api);
        MapQueueRoutes(api);
        return app;
    }

    private static void MapLookups(RouteGroupBuilder api, string path, string name, string kind)
    {
        api.MapGet($"/{path}", async (bool? includeRetired, TapReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.ListLookupsAsync(kind, includeRetired ?? false, ct)))
            .WithName($"{name}_list");

        api.MapPost($"/{path}", async (
                LookupRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Created($"/api/{path}", await executor.ExecuteAsync<CreateLookupCommand, LookupDto>(
                    new CreateLookupCommand(kind, body.Name, body.Colour), commandId, ct)))
            .WithName($"{name}_create")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // Registered before {id} so "order" is never read as an id.
        api.MapPut($"/{path}/order", async (
                ReorderRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<ReorderLookupCommand, IReadOnlyList<LookupDto>>(
                    new ReorderLookupCommand(kind, body.Ids), commandId, ct)))
            .WithName($"{name}_reorder")
            .ProducesProblem(StatusCodes.Status400BadRequest);

        api.MapPut($"/{path}/{{id:guid}}", async (
                Guid id, LookupUpdateRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<UpdateLookupCommand, LookupDto>(
                    new UpdateLookupCommand(kind, id, body.Name, body.Version, body.Colour), commandId, ct)))
            .WithName($"{name}_update")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost($"/{path}/{{id:guid}}/retire", async (
                Guid id, VersionRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RetireLookupCommand, LookupDto>(
                    new RetireLookupCommand(kind, id, body.Version), commandId, ct)))
            .WithName($"{name}_retire")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost($"/{path}/{{id:guid}}/restore", async (
                Guid id, VersionRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RestoreLookupCommand, LookupDto>(
                    new RestoreLookupCommand(kind, id, body.Version), commandId, ct)))
            .WithName($"{name}_restore")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static void MapTapRoutes(RouteGroupBuilder api)
    {
        api.MapGet("/taps", async (bool? includeRetired, Guid? locationId, TapReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.ListTapsAsync(includeRetired ?? false, locationId, ct)))
            .WithName("taps_list");

        api.MapPost("/taps", async (
                TapRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Created("/api/taps", await executor.ExecuteAsync<CreateTapCommand, TapDto>(
                    new CreateTapCommand(body.Name, body.LocationId, body.TypeId, body.Notes), commandId, ct)))
            .WithName("taps_create")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPut("/taps/order", async (
                TapOrderRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<ReorderTapsCommand, IReadOnlyList<TapDto>>(
                    new ReorderTapsCommand(body.Items), commandId, ct)))
            .WithName("taps_reorder")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPut("/taps/{id:guid}", async (
                Guid id, TapUpdateRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<UpdateTapCommand, TapDto>(
                    new UpdateTapCommand(id, body.Name, body.LocationId, body.TypeId, body.Notes, body.Version), commandId, ct)))
            .WithName("taps_update")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/taps/{id:guid}/retire", async (
                Guid id, VersionRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RetireTapCommand, TapDto>(new RetireTapCommand(id, body.Version), commandId, ct)))
            .WithName("taps_retire")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/taps/{id:guid}/restore", async (
                Guid id, VersionRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RestoreTapCommand, TapDto>(new RestoreTapCommand(id, body.Version), commandId, ct)))
            .WithName("taps_restore")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/taps/{id:guid}/assign", async (
                Guid id, AssignRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<AssignKegToTapCommand, AssignResult>(
                    new AssignKegToTapCommand(id, body.KegFillId, body.At, body.MoveFromTap ?? false, body.Replace ?? true), commandId, ct)))
            .WithName("taps_assign")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/taps/{id:guid}/clear", async (
                Guid id, ClearRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<ClearTapCommand, ClearResult>(new ClearTapCommand(id, body.At), commandId, ct)))
            .WithName("taps_clear")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapGet("/taps/{id:guid}/history", async (Guid id, TapReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.GetHistoryAsync(id, ct)))
            .WithName("taps_history")
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static void MapQueueRoutes(RouteGroupBuilder api)
    {
        api.MapGet("/taps/{id:guid}/queue", async (Guid id, TapReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.GetQueueAsync(id, ct)))
            .WithName("tap_queue_get")
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost("/taps/{id:guid}/queue", async (
                Guid id, QueueAddRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Created($"/api/taps/{id}/queue", await executor.ExecuteAsync<AddQueueItemCommand, QueueItemDto>(
                    new AddQueueItemCommand(id, body.BrewId, body.KegFillId, body.IndicativeDate, body.Notes, body.Position), commandId, ct)))
            .WithName("tap_queue_add")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPut("/taps/{id:guid}/queue/order", async (
                Guid id, QueueOrderRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<ReorderQueueCommand, IReadOnlyList<QueueItemDto>>(
                    new ReorderQueueCommand(id, body.ItemIds), commandId, ct)))
            .WithName("tap_queue_reorder")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPut("/tap-queue-items/{id:guid}", async (
                Guid id, QueueUpdateRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<UpdateQueueItemCommand, QueueItemDto>(
                    new UpdateQueueItemCommand(id, body.KegFillId, body.IndicativeDate, body.Notes, body.TapId, body.Version), commandId, ct)))
            .WithName("tap_queue_items_update")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapDelete("/tap-queue-items/{id:guid}", async (
                Guid id, string version, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RemoveQueueItemCommand, QueueItemDto>(
                    new RemoveQueueItemCommand(id, version), commandId, ct)))
            .WithName("tap_queue_items_remove")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }
}
