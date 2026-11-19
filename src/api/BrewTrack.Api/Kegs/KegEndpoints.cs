using BrewTrack.Api.Brews;
using BrewTrack.Api.Platform.Commands;
using Microsoft.AspNetCore.Mvc;

namespace BrewTrack.Api.Kegs;

/// <summary>The Kegs endpoints (API Outline, section 6). Handlers are thin: they build a command and run it through the pipeline.</summary>
public static class KegEndpoints
{
    private const string CommandIdHeader = "X-Command-Id";

    public static IEndpointRouteBuilder MapKegs(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").WithTags("Kegs");

        api.MapGet("/keg-grid", async (DateOnly from, int? weeks, bool? includeRetired, KegReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.GetGridAsync(from, weeks, includeRetired ?? false, ct)))
            .WithName("keg_grid_get")
            .ProducesProblem(StatusCodes.Status400BadRequest);

        MapKegRoutes(api);
        MapFillRoutes(api);
        MapLoanRoutes(api);
        return app;
    }

    private static void MapKegRoutes(RouteGroupBuilder api)
    {
        api.MapGet("/kegs", async (bool? includeRetired, KegReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.ListKegsAsync(includeRetired ?? false, ct)))
            .WithName("kegs_list");

        api.MapPost("/kegs", async (
                KegRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Created("/api/kegs", await executor.ExecuteAsync<CreateKegCommand, KegDto>(
                    new CreateKegCommand(body.Name, body.VolumeL, body.Type, body.Notes), commandId, ct)))
            .WithName("kegs_create")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // Registered before {id} so "order" is never read as an id.
        api.MapPut("/kegs/order", async (
                ReorderRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<ReorderKegsCommand, IReadOnlyList<KegDto>>(
                    new ReorderKegsCommand(body.Ids), commandId, ct)))
            .WithName("kegs_reorder")
            .ProducesProblem(StatusCodes.Status400BadRequest);

        api.MapGet("/kegs/{id:guid}", async (Guid id, KegReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.GetKegAsync(id, ct)))
            .WithName("kegs_get")
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPut("/kegs/{id:guid}", async (
                Guid id, KegUpdateRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<UpdateKegCommand, KegDto>(
                    new UpdateKegCommand(id, body.Name, body.VolumeL, body.Type, body.Notes, body.Version), commandId, ct)))
            .WithName("kegs_update")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/kegs/{id:guid}/retire", async (
                Guid id, VersionRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RetireKegCommand, KegDto>(new RetireKegCommand(id, body.Version), commandId, ct)))
            .WithName("kegs_retire")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/kegs/{id:guid}/restore", async (
                Guid id, VersionRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<RestoreKegCommand, KegDto>(new RestoreKegCommand(id, body.Version), commandId, ct)))
            .WithName("kegs_restore")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapGet("/kegs/{id:guid}/fills", async (Guid id, KegReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.ListFillsAsync(id, null, null, null, null, ct)))
            .WithName("kegs_fills");
    }

    private static void MapFillRoutes(RouteGroupBuilder api)
    {
        api.MapGet("/keg-fills", async (
                Guid? kegId, Guid? brewId, string? status, DateOnly? from, DateOnly? to, KegReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.ListFillsAsync(kegId, brewId, status, from, to, ct)))
            .WithName("keg_fills_list")
            .ProducesProblem(StatusCodes.Status400BadRequest);

        api.MapPost("/keg-fills", async (
                FillRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Created("/api/keg-fills", await executor.ExecuteAsync<CreateFillCommand, KegFillDto>(
                    new CreateFillCommand(body.KegId, body.BrewId, body.Label, body.VolumeL, body.FilledWeek, body.ExpectedEmptyWeek,
                        body.Status, body.Notes), commandId, ct)))
            .WithName("keg_fills_create")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/brews/{brewId:guid}/keg-fills", async (
                Guid brewId, SplitFillsRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Created("/api/keg-fills", await executor.ExecuteAsync<SplitBrewFillsCommand, IReadOnlyList<KegFillDto>>(
                    new SplitBrewFillsCommand(brewId, body.Fills), commandId, ct)))
            .WithName("brews_split_fills")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapGet("/keg-fills/{id:guid}", async (Guid id, KegReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.GetFillAsync(id, ct)))
            .WithName("keg_fills_get")
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPut("/keg-fills/{id:guid}", async (
                Guid id, FillUpdateRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<UpdateFillCommand, KegFillDto>(
                    new UpdateFillCommand(id, body.KegId, body.BrewId, body.Label, body.VolumeL, body.FilledWeek, body.ExpectedEmptyWeek,
                        body.Status, body.EmptiedWeek, body.Notes, body.Version), commandId, ct)))
            .WithName("keg_fills_update")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/keg-fills/{id:guid}/empty", async (
                Guid id, EmptyFillRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<EmptyFillCommand, KegFillDto>(
                    new EmptyFillCommand(id, body.EmptiedWeek, body.Version), commandId, ct)))
            .WithName("keg_fills_empty")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapDelete("/keg-fills/{id:guid}", async (
                Guid id, string version, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<DeleteFillCommand, KegFillDto>(new DeleteFillCommand(id, version), commandId, ct)))
            .WithName("keg_fills_delete")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static void MapLoanRoutes(RouteGroupBuilder api)
    {
        api.MapGet("/keg-loans", async (bool? open, bool? overdue, Guid? kegId, KegReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.ListLoansAsync(open, overdue, kegId, ct)))
            .WithName("keg_loans_list");

        api.MapPost("/kegs/{id:guid}/loans", async (
                Guid id, LoanRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Created("/api/keg-loans", await executor.ExecuteAsync<LoanKegCommand, KegLoanDto>(
                    new LoanKegCommand(id, body.Borrower, body.DateOut, body.ExpectedReturn, body.Notes), commandId, ct)))
            .WithName("kegs_loan")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPut("/keg-loans/{id:guid}", async (
                Guid id, LoanUpdateRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<UpdateLoanCommand, KegLoanDto>(
                    new UpdateLoanCommand(id, body.Borrower, body.DateOut, body.ExpectedReturn, body.Notes, body.Version), commandId, ct)))
            .WithName("keg_loans_update")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapPost("/keg-loans/{id:guid}/return", async (
                Guid id, ReturnLoanRequest body, [FromHeader(Name = CommandIdHeader)] Guid? commandId, CommandExecutor executor, CancellationToken ct) =>
                TypedResults.Ok(await executor.ExecuteAsync<ReturnLoanCommand, KegLoanDto>(
                    new ReturnLoanCommand(id, body.ReturnedOn, body.Version), commandId, ct)))
            .WithName("keg_loans_return")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }
}
