namespace BrewTrack.Api.Dashboard;

/// <summary>The home screen endpoint (API Outline, section 11d). Read-only.</summary>
public static class DashboardEndpoints
{
    public static IEndpointRouteBuilder MapDashboard(this IEndpointRouteBuilder app)
    {
        app.MapGroup("/api").WithTags("Dashboard")
            .MapGet("/dashboard", async (DashboardService dashboard, CancellationToken ct) => TypedResults.Ok(await dashboard.GetAsync(ct)))
            .WithName("dashboard_get");
        return app;
    }
}
