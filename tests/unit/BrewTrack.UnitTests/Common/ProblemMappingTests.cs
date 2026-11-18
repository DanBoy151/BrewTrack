using BrewTrack.Api.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace BrewTrack.UnitTests.Common;

public class ProblemMappingTests
{
    private static readonly DefaultHttpContext Context = new();

    [Fact]
    public void An_app_exception_keeps_its_status_code_and_errors()
    {
        var ex = AppException.Validation(new Dictionary<string, string[]> { ["units.system"] = ["Bad."] });

        var problem = ProblemExceptionHandler.Map(ex, Context, NullLogger.Instance);

        problem.Status.ShouldBe(400);
        problem.Extensions["code"].ShouldBe("VALIDATION_FAILED");
        problem.Type.ShouldBe("urn:brewtrack:problem:VALIDATION_FAILED");
        var errors = (IReadOnlyDictionary<string, string[]>)problem.Extensions["errors"]!;
        errors["units.system"].ShouldBe(["Bad."]);
    }

    [Fact]
    public void A_concurrency_exception_becomes_a_409_with_the_documented_code()
    {
        var problem = ProblemExceptionHandler.Map(new DbUpdateConcurrencyException(), Context, NullLogger.Instance);

        problem.Status.ShouldBe(409);
        problem.Extensions["code"].ShouldBe("CONCURRENCY_CONFLICT");
    }

    [Fact]
    public void An_unexpected_exception_becomes_a_500_with_a_correlation_id_and_no_internals()
    {
        var problem = ProblemExceptionHandler.Map(new InvalidOperationException("secret detail"), Context, NullLogger.Instance);

        problem.Status.ShouldBe(500);
        problem.Extensions["code"].ShouldBe("INTERNAL_ERROR");
        problem.Extensions["correlationId"].ShouldNotBeNull();
        problem.Detail!.ShouldNotContain("secret detail");
    }

    [Fact]
    public void A_malformed_request_becomes_a_400()
    {
        var problem = ProblemExceptionHandler.Map(new BadHttpRequestException("bad json"), Context, NullLogger.Instance);

        problem.Status.ShouldBe(400);
        problem.Extensions["code"].ShouldBe("VALIDATION_FAILED");
    }
}
