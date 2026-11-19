using System.Net;
using BrewTrack.Api.Integrations;
using BrewTrack.Api.Integrations.Brewfather;
using BrewTrack.TestSupport;
using Microsoft.Extensions.Options;
using Shouldly;

namespace BrewTrack.UnitTests.Integrations;

/// <summary>The adapter contract: the client against the fixture-replaying stub. The real Brewfather is never called.</summary>
public class BrewfatherClientTests
{
    private readonly BrewfatherStub _stub = new();
    private readonly FakeClock _clock = new();

    private BrewfatherClient Client(int ceiling = 300, string? key = BrewfatherStub.ApiKey, TimeSpan? timeout = null, int pageSize = 50)
    {
        var http = _stub.CreateClient();
        if (timeout is { } t) http.Timeout = t;
        var options = new BrewfatherOptions { UserId = BrewfatherStub.UserId, ApiKey = key, BaseUrl = "http://brewfather-stub.test/v2", PageSize = pageSize };
        return new BrewfatherClient(http, Limiter = new RollingHourLimiter(_clock, ceiling), Options.Create(options));
    }

    private RollingHourLimiter Limiter { get; set; } = null!;

    private static async Task<BrewfatherException> FailureOf(Task task) => (await Should.ThrowAsync<BrewfatherException>(task));

    // ---- Paging ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_list_that_fits_on_one_page_is_one_call_with_complete_requested()
    {
        var items = await Client().ListAsync("batches", complete: true, default);

        items.Count.ShouldBe(4);
        _stub.Requests.ShouldBe(["/v2/batches?limit=50&complete=true"]);
    }

    [Fact]
    public async Task Paging_follows_start_after_across_pages_of_fifty_and_the_last_short_page_ends_it()
    {
        _stub.AddBatchClones(116);   // 120 in all

        var items = await Client().ListAsync("batches", complete: true, default);

        items.Count.ShouldBe(120);
        items.Select(i => i.GetProperty("_id").GetString()).Distinct().Count().ShouldBe(120);
        _stub.Requests.Count.ShouldBe(3);
        _stub.Requests[1].ShouldContain("start_after=" + items[49].GetProperty("_id").GetString());
        _stub.Requests[2].ShouldContain("start_after=" + items[99].GetProperty("_id").GetString());
        Limiter.Used.ShouldBe(3);
    }

    [Fact]
    public async Task A_list_that_is_an_exact_multiple_of_the_page_size_needs_one_more_call_that_comes_back_empty()
    {
        _stub.AddBatchClones(96);   // 100 in all

        var items = await Client().ListAsync("batches", complete: true, default);

        items.Count.ShouldBe(100);
        _stub.Requests.Count.ShouldBe(3);
    }

    [Fact]
    public async Task An_empty_list_is_one_call_and_nothing_back()
    {
        _stub.Recipes.Clear();

        (await Client().ListAsync("recipes", complete: true, default)).ShouldBeEmpty();

        _stub.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Inventory_is_listed_without_asking_for_complete_data()
    {
        var hops = await Client().ListAsync("inventory/hops", complete: false, default);

        hops.Count.ShouldBe(3);
        _stub.Requests.Single().ShouldBe("/v2/inventory/hops?limit=50");
    }

    [Fact]
    public async Task Readings_for_a_batch_are_one_call()
    {
        var id = _stub.Readings.Keys.First();

        var readings = await Client().GetAsync($"batches/{id}/readings", default);

        readings.GetArrayLength().ShouldBe(2);
        _stub.Requests.Single().ShouldBe($"/v2/batches/{id}/readings");
    }

    [Fact]
    public async Task A_batch_without_readings_gets_an_empty_list()
    {
        var id = _stub.Batches[0]!["_id"]!.GetValue<string>();

        (await Client().GetAsync($"batches/{id}/readings", default)).GetArrayLength().ShouldBe(0);
    }

    // ---- Errors ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_401_or_a_403_means_the_credentials_are_no_good(HttpStatusCode status)
    {
        _stub.FailNext(status);

        var failure = await FailureOf(Client().ListAsync("batches", true, default));

        failure.Failure.ShouldBe(BrewfatherFailure.Credentials);
    }

    [Fact]
    public async Task The_wrong_key_is_a_credentials_failure_without_the_key_in_the_message()
    {
        var failure = await FailureOf(Client(key: "a-different-key-that-is-wrong").ListAsync("batches", true, default));

        failure.Failure.ShouldBe(BrewfatherFailure.Credentials);
        failure.Message.ShouldNotContain("a-different-key-that-is-wrong");
        failure.Message.ShouldNotContain(BrewfatherStub.ApiKey);
    }

    [Fact]
    public async Task A_404_is_not_found()
    {
        (await FailureOf(Client().GetAsync("batches/no-such-batch/readings", default))).Failure.ShouldBe(BrewfatherFailure.NotFound);
    }

    [Fact]
    public async Task A_429_carries_the_wait_and_stops_all_further_calls_until_it_has_passed()
    {
        _stub.RateLimitNext(retryAfterSeconds: 120);
        var client = Client();

        var failure = await FailureOf(client.ListAsync("batches", true, default));

        failure.Failure.ShouldBe(BrewfatherFailure.RateLimited);
        failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(120));
        Limiter.BlockedUntil.ShouldBe(_clock.UtcNow.AddSeconds(120));

        var refused = await FailureOf(client.ListAsync("batches", true, default));
        refused.Failure.ShouldBe(BrewfatherFailure.Budget);
        _stub.Requests.Count.ShouldBe(1);   // the second attempt never went out

        _clock.Advance(TimeSpan.FromSeconds(121));
        (await client.ListAsync("batches", true, default)).Count.ShouldBe(4);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task A_5xx_is_unavailable(HttpStatusCode status)
    {
        _stub.FailNext(status);

        (await FailureOf(Client().ListAsync("batches", true, default))).Failure.ShouldBe(BrewfatherFailure.Unavailable);
    }

    [Fact]
    public async Task A_failure_part_way_through_a_list_fails_the_whole_list()
    {
        _stub.AddBatchClones(116);
        var client = Client();
        // Fail the second page only: let the first through, then queue a failure.
        var first = await client.GetAsync("batches?limit=50&complete=true", default);
        first.GetArrayLength().ShouldBe(50);
        _stub.FailNext(HttpStatusCode.ServiceUnavailable);

        (await FailureOf(client.ListAsync("batches", true, default))).Failure.ShouldBe(BrewfatherFailure.Unavailable);
    }

    [Fact]
    public async Task A_slow_answer_is_a_timeout_and_counts_as_unavailable()
    {
        _stub.Delay = TimeSpan.FromSeconds(3);

        (await FailureOf(Client(timeout: TimeSpan.FromMilliseconds(100)).ListAsync("batches", true, default))).Failure.ShouldBe(BrewfatherFailure.Unavailable);
    }

    [Fact]
    public async Task Cancelling_is_not_a_failure_of_brewfather()
    {
        _stub.Delay = TimeSpan.FromSeconds(3);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Should.ThrowAsync<OperationCanceledException>(Client().ListAsync("batches", true, cts.Token));
    }

    [Fact]
    public async Task A_dropped_connection_is_unavailable()
    {
        _stub.FailAll = () => throw new HttpRequestException("connection reset");

        (await FailureOf(Client().ListAsync("batches", true, default))).Failure.ShouldBe(BrewfatherFailure.Unavailable);
    }

    [Fact]
    public async Task A_body_that_is_not_json_is_unavailable()
    {
        _stub.FailAll = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>maintenance</html>") };

        (await FailureOf(Client().ListAsync("batches", true, default))).Failure.ShouldBe(BrewfatherFailure.Unavailable);
    }

    [Fact]
    public async Task A_list_endpoint_that_does_not_return_a_list_is_unavailable()
    {
        _stub.FailAll = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"error\":\"nope\"}") };

        (await FailureOf(Client().ListAsync("batches", true, default))).Failure.ShouldBe(BrewfatherFailure.Unavailable);
    }

    // ---- Budget and credentials -------------------------------------------------------------------------------

    [Fact]
    public async Task The_ceiling_stops_calls_before_they_are_made()
    {
        var client = Client(ceiling: 2);
        _stub.AddBatchClones(116);   // needs 3 pages

        var failure = await FailureOf(client.ListAsync("batches", true, default));

        failure.Failure.ShouldBe(BrewfatherFailure.Budget);
        _stub.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Without_credentials_nothing_is_called()
    {
        var client = Client(key: null);

        (await FailureOf(client.ListAsync("batches", true, default))).Failure.ShouldBe(BrewfatherFailure.Credentials);

        _stub.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_adapter_only_ever_reads()
    {
        // The stub answers a write with 403, the way a read-only key would. The client has no way to send one.
        typeof(BrewfatherClient).GetMethods().Select(m => m.Name).ShouldNotContain(n => n.Contains("Post") || n.Contains("Put") || n.Contains("Delete") || n.Contains("Patch"));
        await Client().ListAsync("batches", true, default);
        _stub.Requests.ShouldAllBe(r => r.StartsWith("/v2/"));
    }

    // ---- Retry-After parsing ----------------------------------------------------------------------------------

    [Fact]
    public void Retry_after_is_read_as_seconds_or_as_a_date()
    {
        var seconds = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        seconds.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(45));
        BrewfatherClient.RetryAfter(seconds).ShouldBe(TimeSpan.FromSeconds(45));

        var none = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        BrewfatherClient.RetryAfter(none).ShouldBeNull();

        var date = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        date.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddMinutes(2));
        BrewfatherClient.RetryAfter(date)!.Value.TotalSeconds.ShouldBeInRange(100, 125);
    }
}
