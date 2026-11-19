using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BrewTrack.TestSupport;

/// <summary>
/// A stand-in for the Brewfather API that replays the sanitised fixtures in <c>tests/fixtures/brewfather</c>, with the same paths, cursor
/// paging (<c>limit</c>, <c>start_after</c>) and <c>complete=true</c> behaviour. It never touches the network, so the real Brewfather is never
/// called from the tests (rate limit and privacy). A test can change the data between syncs or make the next calls fail.
/// </summary>
public sealed class BrewfatherStub : HttpMessageHandler
{
    public const string UserId = "stub-user";
    public const string ApiKey = "stub-key-NOT-A-REAL-KEY";

    private readonly object _lock = new();
    private readonly Queue<Func<HttpResponseMessage>> _failures = new();

    public JsonArray Batches { get; private set; }

    public JsonArray Recipes { get; private set; }

    public Dictionary<string, JsonArray> Inventory { get; } = new();

    public Dictionary<string, JsonArray> Readings { get; } = new();

    /// <summary>Every request received, as path and query.</summary>
    public List<string> Requests { get; } = [];

    /// <summary>When set, every call fails this way until cleared (a down Brewfather).</summary>
    public Func<HttpResponseMessage>? FailAll { get; set; }

    private int _served;
    private int? _failAfter;

    /// <summary>Answers normally for this many calls and then fails every call with a 500, to test a sync that breaks part way.</summary>
    public int? FailAfterCalls
    {
        get => _failAfter;
        set
        {
            lock (_lock)
            {
                _failAfter = value;
                _served = 0;
            }
        }
    }

    /// <summary>Sleeps this long before answering, to test timeouts.</summary>
    public TimeSpan Delay { get; set; }

    public BrewfatherStub()
    {
        var dir = Path.Combine(DateVectors.RepositoryRoot(), "tests", "fixtures", "brewfather");
        JsonArray Load(string file) => (JsonArray)JsonNode.Parse(File.ReadAllText(Path.Combine(dir, file)))!;
        Batches = Load("batches.json");
        Recipes = Load("recipes.json");
        foreach (var type in new[] { "fermentables", "hops", "miscs", "yeasts" }) Inventory[type] = Load($"inventory-{type}.json");
        var readings = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "readings.json")))!;
        foreach (var (id, rows) in readings) Readings[id] = (JsonArray)rows!.DeepClone();
    }

    public HttpClient CreateClient() => new(this) { BaseAddress = new Uri("http://brewfather-stub.test/v2/") };

    /// <summary>Adds copies of the first batch with new ids, so paging across several pages can be tested.</summary>
    public void AddBatchClones(int count)
    {
        var template = Batches[0]!;
        for (var i = 0; i < count; i++)
        {
            var clone = template.DeepClone();
            clone["_id"] = $"gen-batch-{Batches.Count:D4}";
            clone["batchNo"] = 1000 + Batches.Count;
            clone["_rev"] = $"gen-rev-{Batches.Count:D4}";
            Batches.Add(clone);
        }
    }

    public JsonNode Batch(string id) => Batches.First(b => b!["_id"]!.GetValue<string>() == id)!;

    /// <summary>Changes a batch the way Brewfather does when it is edited: a new revision and a later timestamp.</summary>
    public void Touch(string id, Action<JsonNode>? change = null)
    {
        var batch = Batch(id);
        change?.Invoke(batch);
        batch["_rev"] = "edited-" + Guid.NewGuid().ToString("N")[..8];
        batch["_timestamp_ms"] = batch["_timestamp_ms"]!.GetValue<long>() + 60_000;
    }

    public void FailNext(params HttpStatusCode[] codes)
    {
        lock (_lock) foreach (var code in codes) _failures.Enqueue(() => new HttpResponseMessage(code));
    }

    public void RateLimitNext(int retryAfterSeconds)
    {
        lock (_lock)
        {
            _failures.Enqueue(() =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(retryAfterSeconds));
                return response;
            });
        }
    }

    /// <summary>The factory that hands this out disposes it now and then. It holds nothing, so it stays usable.</summary>
    protected override void Dispose(bool disposing)
    {
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (_lock) Requests.Add(request.RequestUri!.PathAndQuery);
        if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);

        var expected = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{UserId}:{ApiKey}"));
        if (request.Headers.Authorization is not { Scheme: "Basic" } auth || auth.Parameter != expected) return new HttpResponseMessage(HttpStatusCode.Unauthorized);

        lock (_lock)
        {
            if (FailAll is not null) return FailAll();
            if (_failures.Count > 0) return _failures.Dequeue()();
            if (_failAfter is { } limit && _served >= limit) return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            _served++;
        }
        if (request.Method != HttpMethod.Get) return new HttpResponseMessage(HttpStatusCode.Forbidden);   // a read-only key, as it should be

        var path = request.RequestUri.AbsolutePath;
        var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries).SkipWhile(s => s != "v2").Skip(1).ToArray();

        return segments switch
        {
            ["batches"] => Page(Batches, query),
            ["recipes"] => Page(Recipes, query),
            ["inventory", var type] when Inventory.ContainsKey(type) => Page(Inventory[type], query),
            ["batches", var id, "readings"] when Batches.Any(b => b!["_id"]!.GetValue<string>() == id) =>
                Json(Readings.TryGetValue(id, out var rows) ? rows : []),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
    }

    private static HttpResponseMessage Page(JsonArray all, System.Collections.Specialized.NameValueCollection query)
    {
        var limit = int.TryParse(query["limit"], out var l) ? l : 10;
        var after = query["start_after"];
        var skip = after is null ? 0 : all.ToList().FindIndex(x => x!["_id"]!.GetValue<string>() == after) + 1;
        var page = new JsonArray(all.Skip(skip).Take(limit).Select(x => x!.DeepClone()).ToArray());
        return Json(page);
    }

    private static HttpResponseMessage Json(JsonNode node) =>
        new(HttpStatusCode.OK) { Content = new StringContent(node.ToJsonString(), Encoding.UTF8, "application/json") };
}
