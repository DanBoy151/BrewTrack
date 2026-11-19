using System.Text.Json;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BrewTrack.Api.Integrations.Brewfather;

/// <summary>
/// The Brewfather adapter (Implementation Plan, stage 3): read everything, then write the cache in one go. A sync is
/// 4 pages of batches, 4 of recipes, 6 of inventory and one readings call per active batch with today's data (16 to 38 calls).
/// Fermenting batches get their readings every sync, Conditioning ones about daily (Spike Findings, section 3).
/// </summary>
public sealed class BrewfatherProvider(IOptions<BrewfatherOptions> options, RollingHourLimiter limiter, IClock clock) : ISyncProvider
{
    public static readonly string[] InventoryTypes = ["fermentables", "hops", "miscs", "yeasts"];

    public string Id => "brewfather";

    public string Name => "Brewfather";

    public bool Configured => options.Value.Configured;

    public bool IsCredentialFailure(Exception error) => error is BrewfatherException { Failure: BrewfatherFailure.Credentials };

    /// <summary>Plain words for the banner. Only this text, never the exception, reaches the user, so nothing secret can leak.</summary>
    public string Describe(Exception error) => error is BrewfatherException e ? e.Message : "The sync failed unexpectedly.";

    public async Task<SyncOutcome> SyncAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var client = services.GetRequiredService<BrewfatherClient>();
        var db = services.GetRequiredService<BrewTrackDb>();
        var zone = await services.GetRequiredService<SettingsService>().GetStringAsync("time.zone", cancellationToken);
        var now = clock.UtcNow;
        var pageSize = options.Value.PageSize;

        // Refuse to start a sync that would not fit in this hour's budget, rather than fail half way through it.
        var cachedBatches = await db.BfBatches.CountAsync(cancellationToken);
        var cachedRecipes = await db.BfRecipes.CountAsync(cancellationToken);
        var active = await db.BfBatches.CountAsync(b => b.Status == "Fermenting" || b.Status == "Conditioning", cancellationToken);
        var estimate = Pages(cachedBatches, pageSize) + Pages(cachedRecipes, pageSize) + InventoryTypes.Length + active;
        if (!limiter.CanAfford(estimate))
            return new SyncOutcome(0, null, limiter.BlockedUntil is { } until
                ? $"Brewfather asked BrewTrack to wait until {until:HH:mm}."
                : $"A sync needs about {estimate} calls and only {limiter.Remaining} calls are left this hour.");

        var calls = limiter.Used;
        var batches = await client.ListAsync("batches", complete: true, cancellationToken);
        var recipes = await client.ListAsync("recipes", complete: true, cancellationToken);
        var inventory = new Dictionary<string, IReadOnlyList<JsonElement>>();
        foreach (var type in InventoryTypes) inventory[type] = await client.ListAsync($"inventory/{type}", complete: false, cancellationToken);

        var fetchedAt = await db.BfReadings.AsNoTracking().ToDictionaryAsync(r => r.BatchId, r => r.FetchedAt, cancellationToken);
        var readings = new Dictionary<string, JsonElement>();
        foreach (var raw in batches)
        {
            var status = BrewfatherNormaliser.Text(raw, "status");
            var id = BrewfatherNormaliser.Text(raw, "_id")!;
            var due = status == "Fermenting"
                || (status == "Conditioning" && (!fetchedAt.TryGetValue(id, out var last) || now - last >= TimeSpan.FromHours(options.Value.ConditioningReadingsHours)));
            if (due) readings[id] = await client.GetAsync($"batches/{Uri.EscapeDataString(id)}/readings", cancellationToken);
        }

        var changes = await BrewfatherCache.ApplyAsync(db, new FetchedData(batches, recipes, inventory, readings), zone, now, cancellationToken);
        return new SyncOutcome(limiter.Used - calls, changes);
    }

    private static int Pages(int items, int pageSize) => Math.Max(1, (items / pageSize) + 1);
}
