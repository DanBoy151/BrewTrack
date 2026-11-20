using BrewTrack.Api.Brews;
using BrewTrack.Api.Platform.Commands;
using Microsoft.AspNetCore.Mvc;

namespace BrewTrack.Api.Integrations;

/// <summary>The Brewfather endpoints (API Outline, section 11): the refresh, the cached copy, overrides and brew linking.</summary>
public static class IntegrationEndpoints
{
    private const string CommandIdHeader = "X-Command-Id";

    public static IEndpointRouteBuilder MapIntegrations(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").WithTags("Brewfather");

        // Starts a sync in the background and answers at once, unless wait=true. A second request while one runs starts nothing.
        api.MapPost("/integrations/{provider}/refresh", async (string provider, bool? wait, SyncCoordinator coordinator, IHostApplicationLifetime lifetime, CancellationToken ct) =>
            {
                if (wait == true) return TypedResults.Ok(await coordinator.RunAsync(provider, ct));
                var found = coordinator.Find(provider) ?? throw Common.AppException.NotFound("There is no such integration.");
                if (!found.Configured || coordinator.IsRunning) return TypedResults.Ok(await coordinator.RunAsync(provider, ct));
                coordinator.StartInBackground(provider, lifetime.ApplicationStopping);
                var status = await coordinator.StatusAsync(found, ct);
                return TypedResults.Ok(new RefreshResult(true, false, status with { Syncing = true }));
            })
            .WithName("integrations_refresh")
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapGet("/brewfather/batches", async (
                string? status, string? q, bool? linked, bool? includeHidden, int? limit, int? offset, IntegrationReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.ListBatchesAsync(status, q, linked, includeHidden ?? false, limit, offset, ct)))
            .WithName("brewfather_batches_list");

        api.MapGet("/brewfather/batches/{id}", async (string id, IntegrationReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.GetBatchAsync(id, ct)))
            .WithName("brewfather_batches_get")
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost("/brewfather/batches/{id}/brew", async (
                string id, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<CreateBrewFromBatchCommand, BrewDto>(new CreateBrewFromBatchCommand(id), commandId, ct)))
            .WithName("brewfather_batches_brew")
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapGet("/brewfather/recipes", async (string? q, IntegrationReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.ListRecipesAsync(q, ct)))
            .WithName("brewfather_recipes_list");

        api.MapGet("/brewfather/recipes/{id}", async (string id, IntegrationReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.GetRecipeAsync(id, ct)))
            .WithName("brewfather_recipes_get")
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapGet("/brewfather/inventory", async (string? type, IntegrationReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.ListInventoryAsync(type, ct)))
            .WithName("brewfather_inventory_list");

        api.MapGet("/overrides", async (string? entityType, string? entityId, bool? drifted, IntegrationReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.ListOverridesAsync(entityType, entityId, drifted, ct)))
            .WithName("overrides_list");

        api.MapPut("/overrides", async (
                OverrideRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<SetOverrideCommand, OverrideDto>(
                    new SetOverrideCommand(body.EntityType, body.EntityId, body.Field, body.Value), commandId, ct)))
            .WithName("overrides_set")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost("/overrides/{id:guid}/keep", async (
                Guid id, VersionOnlyRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<KeepOverrideCommand, OverrideDto>(new KeepOverrideCommand(id, body.Version), commandId, ct)))
            .WithName("overrides_keep")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapDelete("/overrides/{id:guid}", async (
                Guid id, string version, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<ClearOverrideCommand, OverrideDto>(new ClearOverrideCommand(id, version), commandId, ct)))
            .WithName("overrides_clear")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }
}
