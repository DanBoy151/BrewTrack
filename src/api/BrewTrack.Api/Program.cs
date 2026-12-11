using BrewTrack.Api.Dashboard;
using System.Diagnostics;
using System.Text.Json.Serialization;
using BrewTrack.Api;
using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Competitions;
using BrewTrack.Api.Ingredients;
using BrewTrack.Api.Integrations;
using BrewTrack.Api.Kegs;
using BrewTrack.Api.Planning;
using BrewTrack.Api.Taps;
using BrewTrack.Api.Platform;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    // Unknown request properties are rejected, so a typo does not silently do nothing (API Outline, section 2.1).
    options.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    // Numbers must be JSON numbers (the default also accepts "3"), so the API description says plainly `integer` or `number`.
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});
// Without this, a body that cannot be bound gets an empty 400 outside Development. Route it through the
// exception handler so every error has the same application/problem+json shape and a stable code.
builder.Services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddBrewTrack();

var app = builder.Build();

app.UseExceptionHandler();

// One line per request: method, path, command id, status and duration. Bodies are never logged.
app.Use(async (context, next) =>
{
    var stopwatch = Stopwatch.StartNew();
    await next();
    app.Logger.LogInformation("{Method} {Path} command={CommandId} -> {Status} in {Elapsed} ms",
        context.Request.Method, context.Request.Path,
        context.Request.Headers["X-Command-Id"].ToString(), context.Response.StatusCode, stopwatch.ElapsedMilliseconds);
});

app.MapOpenApi("/api/openapi.json");
app.MapPlatform();
app.MapBrews();
app.MapKegs();
app.MapTaps();
app.MapIntegrations();
app.MapCompetitions();
app.MapIngredients();
app.MapPlanning();
app.MapDashboard();

if (app.Configuration.GetValue("Database:MigrateOnStart", true))
{
    await DatabaseInitializer.InitialiseAsync(app.Services, app.Logger);
}

await app.RunAsync();

// Lets the integration tests start the app with WebApplicationFactory.
public partial class Program;
