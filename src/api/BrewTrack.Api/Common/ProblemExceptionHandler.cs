using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Common;

/// <summary>Maps exceptions to application/problem+json with a stable code.</summary>
public sealed class ProblemExceptionHandler(ILogger<ProblemExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var problem = Map(exception, context, logger);
        context.Response.StatusCode = problem.Status ?? 500;
        await context.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json", cancellationToken);
        return true;
    }

    public static ProblemDetails Map(Exception exception, HttpContext context, ILogger logger)
    {
        switch (exception)
        {
            case AppException app:
            {
                var p = new ProblemDetails
                {
                    Type = $"urn:brewtrack:problem:{app.Code}",
                    Title = app.Title,
                    Status = app.Status,
                    Detail = app.Detail,
                };
                p.Extensions["code"] = app.Code;
                if (app.Errors is not null) p.Extensions["errors"] = app.Errors;
                if (app.Current is not null) p.Extensions["current"] = app.Current;
                return p;
            }
            case DbUpdateConcurrencyException:
            {
                var p = new ProblemDetails
                {
                    Type = "urn:brewtrack:problem:CONCURRENCY_CONFLICT",
                    Title = "This item was changed elsewhere",
                    Status = 409,
                    Detail = "Reload and try again.",
                };
                p.Extensions["code"] = "CONCURRENCY_CONFLICT";
                return p;
            }
            case BadHttpRequestException bad:
            {
                var p = new ProblemDetails
                {
                    Type = "urn:brewtrack:problem:VALIDATION_FAILED",
                    Title = "Validation failed",
                    Status = 400,
                    Detail = bad.InnerException?.Message ?? bad.Message,
                };
                p.Extensions["code"] = "VALIDATION_FAILED";
                return p;
            }
            default:
            {
                var correlationId = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
                logger.LogError(exception, "Unhandled exception. Correlation id {CorrelationId}", correlationId);
                var p = new ProblemDetails
                {
                    Type = "urn:brewtrack:problem:INTERNAL_ERROR",
                    Title = "Unexpected error",
                    Status = 500,
                    Detail = "Something went wrong. Quote the correlation id when reporting it.",
                };
                p.Extensions["code"] = "INTERNAL_ERROR";
                p.Extensions["correlationId"] = correlationId;
                return p;
            }
        }
    }
}
