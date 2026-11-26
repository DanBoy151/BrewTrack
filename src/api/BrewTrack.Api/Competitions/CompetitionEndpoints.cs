using BrewTrack.Api.Brews;
using BrewTrack.Api.Platform.Commands;
using Microsoft.AspNetCore.Mvc;

namespace BrewTrack.Api.Competitions;

/// <summary>The competition, entry, medal, Brewer of the Year and notification endpoints (API Outline, section 11b). Handlers are thin.</summary>
public static class CompetitionEndpoints
{
    private const string CommandIdHeader = "X-Command-Id";

    public static IEndpointRouteBuilder MapCompetitions(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").WithTags("Competitions");

        MapCompetitionRoutes(api);
        MapEntryRoutes(api);
        MapScoresheetRoutes(api);
        MapResultRoutes(api);
        MapNotificationRoutes(api);
        return app;
    }

    private static void MapCompetitionRoutes(RouteGroupBuilder api)
    {
        api.MapGet("/competitions", async (bool? includeRetired, int? year, CompetitionReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.ListAsync(includeRetired ?? false, year, ct)))
            .WithName("competitions_list");

        api.MapPost("/competitions", async (
                CompetitionRequest b, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Created("/api/competitions", await executor.ExecuteAsync<CreateCompetitionCommand, CompetitionDto>(
                    new CreateCompetitionCommand(b.Name, b.Location, b.Website, b.EntryFee, b.FeeCurrency, b.MaxEntries, b.ShippingDetails,
                        b.EligibleStyles, b.Categories, b.EntryDeadline, b.JudgingDate, b.ShippingDeadline, b.ConditionBy, b.BrewBy, b.CountsTowardBoty, b.Notes),
                    commandId, ct)))
            .WithName("competitions_create")
            .ProducesProblem(StatusCodes.Status400BadRequest);

        api.MapGet("/competitions/{id:guid}", async (Guid id, CompetitionReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.GetAsync(id, ct)))
            .WithName("competitions_get")
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPut("/competitions/{id:guid}", async (
                Guid id, CompetitionUpdateRequest b, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<UpdateCompetitionCommand, CompetitionDto>(
                    new UpdateCompetitionCommand(id, b.Name, b.Location, b.Website, b.EntryFee, b.FeeCurrency, b.MaxEntries, b.ShippingDetails,
                        b.EligibleStyles, b.Categories, b.EntryDeadline, b.JudgingDate, b.ShippingDeadline, b.ConditionBy, b.BrewBy, b.CountsTowardBoty, b.Notes, b.Version),
                    commandId, ct)))
            .WithName("competitions_update")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/competitions/{id:guid}/reset-deadlines", async (
                Guid id, ResetDeadlinesRequest b, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<ResetDeadlinesCommand, CompetitionDto>(new ResetDeadlinesCommand(id, b.Fields, b.Version), commandId, ct)))
            .WithName("competitions_reset_deadlines")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/competitions/{id:guid}/retire", async (
                Guid id, VersionRequest b, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RetireCompetitionCommand, CompetitionDto>(new RetireCompetitionCommand(id, b.Version), commandId, ct)))
            .WithName("competitions_retire")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/competitions/{id:guid}/restore", async (
                Guid id, VersionRequest b, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RestoreCompetitionCommand, CompetitionDto>(new RestoreCompetitionCommand(id, b.Version), commandId, ct)))
            .WithName("competitions_restore")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static void MapEntryRoutes(RouteGroupBuilder api)
    {
        api.MapGet("/competition-entries", async (Guid? competitionId, Guid? brewId, bool? includeRetired, CompetitionReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.ListEntriesAsync(competitionId, brewId, includeRetired ?? false, ct)))
            .WithName("competition_entries_list");

        api.MapPost("/competition-entries", async (
                EntryRequest b, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Created("/api/competition-entries", await executor.ExecuteAsync<CreateEntryCommand, EntryDto>(
                    new CreateEntryCommand(b.CompetitionId, b.BrewId, b.BfBatchId, b.Category, b.Style, b.Status, b.Notes), commandId, ct)))
            .WithName("competition_entries_create")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapGet("/competition-entries/{id:guid}", async (Guid id, CompetitionReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.GetEntryAsync(id, ct)))
            .WithName("competition_entries_get")
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPut("/competition-entries/{id:guid}", async (
                Guid id, EntryUpdateRequest b, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<UpdateEntryCommand, EntryDto>(
                    new UpdateEntryCommand(id, b.CompetitionId, b.Category, b.Style, b.Status, b.Notes, b.Version), commandId, ct)))
            .WithName("competition_entries_update")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPut("/competition-entries/{id:guid}/result", async (
                Guid id, ResultRequest b, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RecordResultCommand, EntryDto>(
                    new RecordResultCommand(id, b.Medal, b.Placing, b.Score, b.ResultNotes, b.Version), commandId, ct)))
            .WithName("competition_entries_result")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/competition-entries/{id:guid}/retire", async (
                Guid id, VersionRequest b, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RetireEntryCommand, EntryDto>(new RetireEntryCommand(id, b.Version), commandId, ct)))
            .WithName("competition_entries_retire")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/competition-entries/{id:guid}/restore", async (
                Guid id, VersionRequest b, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RestoreEntryCommand, EntryDto>(new RestoreEntryCommand(id, b.Version), commandId, ct)))
            .WithName("competition_entries_restore")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static void MapScoresheetRoutes(RouteGroupBuilder api)
    {
        api.MapPost("/scoresheet-links", async (
                ScoresheetRequest b, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Created("/api/scoresheet-links", await executor.ExecuteAsync<AddScoresheetCommand, ScoresheetDto>(
                    new AddScoresheetCommand(b.EntryId, b.Url, b.Title), commandId, ct)))
            .WithName("scoresheet_links_create")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapDelete("/scoresheet-links/{id:guid}", async (
                Guid id, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RemoveScoresheetCommand, ScoresheetDto>(new RemoveScoresheetCommand(id), commandId, ct)))
            .WithName("scoresheet_links_delete")
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static void MapResultRoutes(RouteGroupBuilder api)
    {
        api.MapGet("/medals", async (int? year, Guid? competitionId, CompetitionReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.MedalsAsync(year, competitionId, ct)))
            .WithName("medals_get");

        api.MapGet("/boty", async (int? year, CompetitionReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.BotyAsync(year, ct)))
            .WithName("boty_get");
    }

    private static void MapNotificationRoutes(RouteGroupBuilder api)
    {
        api.MapGet("/notifications", async (bool? popups, NotificationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListAsync(popups ?? false, ct)))
            .WithName("notifications_list");

        api.MapPost("/notifications/shown", async (ShownRequest b, NotificationService service, CancellationToken ct) =>
                TypedResults.Ok(new { marked = await service.MarkShownAsync(b.Ids ?? [], ct) }))
            .WithName("notifications_shown");
    }
}
