using Microsoft.AspNetCore.Mvc;

namespace BrewTrack.Api.Planning;

/// <summary>The order planner endpoints. Both only read, so there is nothing to audit or undo.</summary>
public static class PlanningEndpoints
{
    public static IEndpointRouteBuilder MapPlanning(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/planning").WithTags("Planning");

        api.MapGet("/brews", async (PlanningReader reader, CancellationToken ct) => TypedResults.Ok(await reader.BrewsAsync(ct)))
            .WithName("planning_brews");

        api.MapGet("/requirements", async ([FromQuery] Guid[] brewId, PlanningReader reader, CancellationToken ct) =>
                TypedResults.Ok(await reader.RequirementsAsync(brewId, ct)))
            .WithName("planning_requirements")
            .ProducesProblem(StatusCodes.Status400BadRequest);

        return app;
    }
}
