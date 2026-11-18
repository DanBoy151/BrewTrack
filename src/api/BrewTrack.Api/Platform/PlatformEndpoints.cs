using System.Text;
using System.Text.Json;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Audit;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Export;
using BrewTrack.Api.Platform.Settings;
using BrewTrack.Api.Platform.Undo;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace BrewTrack.Api.Platform;

public sealed record ProviderStatus(string Id, string Name, string State, DateTimeOffset? LastSuccessAt, string? LastError);

public sealed record StatusResponse(string AppVersion, DateTimeOffset ServerTime, IReadOnlyList<ProviderStatus> Providers);

/// <summary>The Platform endpoints (API Outline, section 4). Handlers are thin; the work is in services and command handlers.</summary>
public static class PlatformEndpoints
{
    private const string CommandIdHeader = "X-Command-Id";

    public static IEndpointRouteBuilder MapPlatform(this IEndpointRouteBuilder app)
    {
        // Liveness for Docker. Not under /api and not part of the API description.
        app.MapGet("/health", async (BrewTrackDb db, CancellationToken ct) =>
                await db.Database.CanConnectAsync(ct)
                    ? Results.Ok(new { status = "ok" })
                    : Results.Json(new { status = "database unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable))
            .ExcludeFromDescription();

        var api = app.MapGroup("/api").WithTags("Platform");

        api.MapGet("/status", (IClock clock) =>
                TypedResults.Ok(new StatusResponse(AppInfo.Version, clock.UtcNow, [])))
            .WithName("status_get");

        api.MapGet("/settings", async (SettingsService settings, CancellationToken ct) =>
                TypedResults.Ok(await settings.GetAllAsync(ct)))
            .WithName("settings_get");

        api.MapPatch("/settings", async (
                Dictionary<string, JsonElement> changes,
                [FromHeader(Name = CommandIdHeader)] Guid? commandId,
                CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<PatchSettingsCommand, Dictionary<string, JsonElement>>(
                    new PatchSettingsCommand(changes), commandId, ct)))
            .WithName("settings_patch")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapGet("/history", async (
                string? entityType, Guid? entityId, Guid? commandId, long? before, int? limit,
                HistoryService history, CancellationToken ct) =>
                TypedResults.Ok(await history.GetPageAsync(entityType, entityId, commandId, before, limit, ct)))
            .WithName("history_list");

        api.MapGet("/history/{commandId:guid}", async (Guid commandId, HistoryService history, CancellationToken ct) =>
                TypedResults.Ok(await history.GetCommandAsync(commandId, ct)))
            .WithName("history_get")
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost("/commands/{commandId:guid}/undo", async (
                Guid commandId,
                [FromHeader(Name = CommandIdHeader)] Guid? newCommandId,
                CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<UndoCommand, UndoResult>(
                    new UndoCommand(commandId), newCommandId, ct)))
            .WithName("commands_undo")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapGet("/export", async (ExportService exporter, IClock clock, CancellationToken ct) =>
            {
                var document = await exporter.BuildAsync(ct);
                var bytes = Encoding.UTF8.GetBytes(ExportService.ToJson(document));
                return Results.File(bytes, "application/json", $"brewtrack-{clock.UtcNow:yyyy-MM-dd}.json");
            })
            .WithName("export_get")
            .Produces(StatusCodes.Status200OK, contentType: "application/json");

        api.MapPost("/import/preview", async (JsonElement document, ImportService import, CancellationToken ct) =>
                TypedResults.Ok(await import.PreviewAsync(document, ct)))
            .WithName("import_preview")
            .ProducesProblem(StatusCodes.Status400BadRequest);

        api.MapPost("/import", async (ImportRequest request, ImportService import, CancellationToken ct) =>
                TypedResults.Ok(await import.ImportAsync(request, ct)))
            .WithName("import_run")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }
}
