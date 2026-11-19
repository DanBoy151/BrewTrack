using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BrewTrack.Api.Common;
using Microsoft.Extensions.Options;

namespace BrewTrack.Api.Integrations.Brewfather;

public sealed class BrewfatherOptions
{
    public const string Section = "Brewfather";

    /// <summary>From the <c>BREWFATHER_USER_ID</c> environment variable. Server side only.</summary>
    public string? UserId { get; set; }

    /// <summary>From the <c>BREWFATHER_API_KEY</c> environment variable. Server side only, never returned or logged.</summary>
    public string? ApiKey { get; set; }

    public string BaseUrl { get; set; } = "https://api.brewfather.app/v2";

    /// <summary>The ceiling BrewTrack puts on its own calls per rolling hour. Brewfather documents 500.</summary>
    public int MaxCallsPerHour { get; set; } = 300;

    public int PageSize { get; set; } = 50;

    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>How often a Conditioning batch's readings are fetched, since they are sparse manual entries (Spike Findings, section 3).</summary>
    public int ConditioningReadingsHours { get; set; } = 24;

    public bool Configured => !string.IsNullOrWhiteSpace(UserId) && !string.IsNullOrWhiteSpace(ApiKey);
}

public enum BrewfatherFailure
{
    /// <summary>401 or 403: the key is wrong or lacks a scope. Trying again will not help.</summary>
    Credentials,
    NotFound,
    /// <summary>429, with a time to wait.</summary>
    RateLimited,
    /// <summary>5xx, a timeout, a dropped connection, or a body that is not JSON.</summary>
    Unavailable,
    /// <summary>BrewTrack's own ceiling was reached, so the call was not made.</summary>
    Budget,
}

/// <summary>A Brewfather call failed. The message never contains the key, which is only ever put in the request header.</summary>
public sealed class BrewfatherException(BrewfatherFailure failure, string message, TimeSpan? retryAfter = null) : Exception(message)
{
    public BrewfatherFailure Failure { get; } = failure;

    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>
/// Reads from Brewfather (Spike Findings, section 4). GET only. Cursor paging with <c>limit</c> and <c>start_after</c>, a rolling-hour
/// call counter that refuses to go over its ceiling, and <c>Retry-After</c> honoured on a 429.
/// </summary>
public sealed class BrewfatherClient(HttpClient http, RollingHourLimiter limiter, IOptions<BrewfatherOptions> options)
{
    private BrewfatherOptions Options => options.Value;

    /// <summary>Every item of a list endpoint, page by page. A short page is the last one.</summary>
    public async Task<List<JsonElement>> ListAsync(string path, bool complete, CancellationToken cancellationToken)
    {
        var items = new List<JsonElement>();
        string? after = null;
        while (true)
        {
            var query = $"limit={Options.PageSize}" + (complete ? "&complete=true" : "") + (after is null ? "" : $"&start_after={Uri.EscapeDataString(after)}");
            var page = await GetAsync($"{path}?{query}", cancellationToken);
            if (page.ValueKind != JsonValueKind.Array) throw new BrewfatherException(BrewfatherFailure.Unavailable, $"{path} did not return a list.");
            var count = 0;
            foreach (var item in page.EnumerateArray())
            {
                items.Add(item);
                count++;
                after = BrewfatherNormaliser.Text(item, "_id") ?? throw new BrewfatherException(BrewfatherFailure.Unavailable, $"An item of {path} has no _id.");
            }
            if (count < Options.PageSize) return items;
        }
    }

    public async Task<JsonElement> GetAsync(string pathAndQuery, CancellationToken cancellationToken)
    {
        if (!Options.Configured) throw new BrewfatherException(BrewfatherFailure.Credentials, "Brewfather is not configured.");
        if (!limiter.TryRecord())
            throw new BrewfatherException(BrewfatherFailure.Budget, "BrewTrack's own limit on Brewfather calls for this hour has been reached.");

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Options.BaseUrl.TrimEnd('/')}/{pathAndQuery.TrimStart('/')}");
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Options.UserId}:{Options.ApiKey}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new BrewfatherException(BrewfatherFailure.Unavailable, "Brewfather did not answer in time.");
        }
        catch (HttpRequestException)
        {
            throw new BrewfatherException(BrewfatherFailure.Unavailable, "Brewfather could not be reached.");
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new BrewfatherException(BrewfatherFailure.Credentials, $"Brewfather refused the key ({status}). Check it exists and has read access.");
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new BrewfatherException(BrewfatherFailure.NotFound, "Brewfather has no such item.");
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var wait = RetryAfter(response) ?? TimeSpan.FromMinutes(1);
                limiter.Block(wait);
                throw new BrewfatherException(BrewfatherFailure.RateLimited, $"Brewfather asked BrewTrack to wait {wait.TotalSeconds:0} seconds.", wait);
            }
            if (!response.IsSuccessStatusCode)
                throw new BrewfatherException(BrewfatherFailure.Unavailable, $"Brewfather answered {status}.");

            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                return document.RootElement.Clone();
            }
            catch (JsonException)
            {
                throw new BrewfatherException(BrewfatherFailure.Unavailable, "Brewfather sent something that is not JSON.");
            }
            catch (HttpRequestException)
            {
                throw new BrewfatherException(BrewfatherFailure.Unavailable, "The connection to Brewfather dropped.");
            }
        }
    }

    /// <summary><c>Retry-After</c> is a number of seconds or a date.</summary>
    public static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header?.Delta is { } delta) return delta;
        if (header?.Date is { } date) return date - DateTimeOffset.UtcNow;
        return response.Headers.TryGetValues("Retry-After", out var values) && double.TryParse(values.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? TimeSpan.FromSeconds(seconds)
            : null;
    }
}
