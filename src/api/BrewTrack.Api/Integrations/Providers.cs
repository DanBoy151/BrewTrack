using BrewTrack.Api.Common;
using BrewTrack.Api.Integrations.Brewfather;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Settings;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Integrations;

/// <summary>What one sync did.</summary>
/// <param name="Calls">Calls made to the outside service.</param>
/// <param name="Skipped">The sync was not started, with the reason (for example, it would go over the call budget).</param>
public sealed record SyncOutcome(int Calls, CacheChanges? Changes, string? Skipped = null);

/// <summary>
/// An outside service BrewTrack keeps a cached copy of (Implementation Plan, stage 3). Brewfather is the first. Each provider
/// says whether it is set up, and syncs on request. Health is tracked by <see cref="SyncCoordinator"/> from what a sync does.
/// </summary>
public interface ISyncProvider
{
    string Id { get; }

    string Name { get; }

    /// <summary>False until the credentials are set. An unconfigured provider is never synced and raises no banner.</summary>
    bool Configured { get; }

    /// <summary>Reads everything and updates the cache. Throws when the service could not be read, leaving the cache as it was.</summary>
    Task<SyncOutcome> SyncAsync(IServiceProvider services, CancellationToken cancellationToken);

    /// <summary>Whether a failure means the credentials are wrong (down at once) rather than a passing fault.</summary>
    bool IsCredentialFailure(Exception error);

    /// <summary>A message for the user that never includes anything secret.</summary>
    string Describe(Exception error);
}

public sealed record ProviderStatus(
    string Id, string Name, string State, DateTimeOffset? LastSuccessAt, string? LastError, bool Syncing, DateTimeOffset? LastAttemptAt);

public sealed record RefreshResult(bool Started, bool AlreadyRunning, ProviderStatus Provider);

/// <summary>
/// Runs syncs one at a time and keeps each provider's health up to date (Implementation Plan, stage 3). A second request while a
/// sync is running does not start another, whoever asks: the scheduler or a refresh button.
/// </summary>
public sealed class SyncCoordinator(IEnumerable<ISyncProvider> providers, IServiceScopeFactory scopes, IClock clock, ILogger<SyncCoordinator> logger)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile string? _running;

    public bool IsRunning => _running is not null;

    public ISyncProvider? Find(string id) => providers.FirstOrDefault(p => p.Id == id);

    /// <summary>Starts a sync without waiting for it. A failure is logged, and also shows in the provider's health.</summary>
    public void StartInBackground(string providerId, CancellationToken stopping) =>
        _ = Task.Run(async () =>
        {
            try { await RunAsync(providerId, stopping); }
            catch (Exception error) when (error is not OperationCanceledException) { logger.LogError(error, "A background sync of {Provider} failed.", providerId); }
        }, stopping);

    /// <summary>Runs a sync now unless one is already running. Returns what happened.</summary>
    public async Task<RefreshResult> RunAsync(string providerId, CancellationToken cancellationToken)
    {
        var provider = Find(providerId) ?? throw AppException.NotFound("There is no such integration.");
        if (!provider.Configured) return new RefreshResult(false, false, await StatusAsync(provider, cancellationToken));
        if (!await _gate.WaitAsync(0, cancellationToken)) return new RefreshResult(false, true, await StatusAsync(provider, cancellationToken));

        try
        {
            _running = provider.Id;
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<BrewTrackDb>();
            var health = await db.ProviderHealth.FindAsync([provider.Id], cancellationToken);
            if (health is null) db.ProviderHealth.Add(health = new ProviderHealthRow { ProviderId = provider.Id });
            var now = clock.UtcNow;
            try
            {
                var outcome = await provider.SyncAsync(scope.ServiceProvider, cancellationToken);
                if (outcome.Skipped is { } reason) HealthRules.AfterSkip(health, now, reason);
                else HealthRules.AfterSuccess(health, now);
                logger.LogInformation("{Provider} sync finished: {Calls} calls, {Skipped}", provider.Id, outcome.Calls, outcome.Skipped ?? "ok");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error)
            {
                // The message is the provider's own description, which never holds the key.
                var message = provider.Describe(error);
                HealthRules.AfterFailure(health, now, message, provider.IsCredentialFailure(error));
                logger.LogWarning("{Provider} sync failed: {Message}", provider.Id, message);
            }
            await db.SaveChangesAsync(CancellationToken.None);
        }
        finally
        {
            _running = null;
            _gate.Release();
        }
        return new RefreshResult(true, false, await StatusAsync(provider, cancellationToken));
    }

    public async Task<ProviderStatus> StatusAsync(ISyncProvider provider, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BrewTrackDb>();
        var row = await db.ProviderHealth.AsNoTracking().FirstOrDefaultAsync(x => x.ProviderId == provider.Id, cancellationToken);
        return ToStatus(provider, row);
    }

    public async Task<IReadOnlyList<ProviderStatus>> AllAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BrewTrackDb>();
        var rows = await db.ProviderHealth.AsNoTracking().ToDictionaryAsync(x => x.ProviderId, cancellationToken);
        return providers.Select(p => ToStatus(p, rows.GetValueOrDefault(p.Id))).ToList();
    }

    private ProviderStatus ToStatus(ISyncProvider provider, ProviderHealthRow? row) => new(
        provider.Id, provider.Name,
        provider.Configured ? row?.State ?? ProviderStates.Unknown : ProviderStates.Unconfigured,
        row?.LastSuccessAt, row?.LastError, _running == provider.Id, row?.LastAttemptAt);
}

public sealed class SyncOptions
{
    public const string Section = "Sync";

    /// <summary>Off in the tests, which run syncs by hand.</summary>
    public bool SchedulerEnabled { get; set; } = true;

    /// <summary>How often the scheduler looks at whether a sync is due.</summary>
    public int CheckSeconds { get; set; } = 60;
}

/// <summary>
/// Starts a sync for each configured provider when one is due, by the <c>sync.interval_minutes</c> setting (default every 3 hours).
/// A manual refresh counts, because the interval is measured from the last attempt.
/// </summary>
public sealed class SyncScheduler(
    SyncCoordinator coordinator, IEnumerable<ISyncProvider> providers, IServiceScopeFactory scopes, IClock clock,
    Microsoft.Extensions.Options.IOptions<SyncOptions> options, ILogger<SyncScheduler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.SchedulerEnabled) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunDueAsync(stoppingToken);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogError(error, "The sync scheduler hit a problem and will try again.");
            }
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, options.Value.CheckSeconds)), stoppingToken);
        }
    }

    /// <summary>One pass: syncs every configured provider that is due. Public so a test can run a pass without waiting.</summary>
    public async Task RunDueAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BrewTrackDb>();
        var minutes = await scope.ServiceProvider.GetRequiredService<SettingsService>().GetIntAsync("sync.interval_minutes", cancellationToken);
        foreach (var provider in providers.Where(p => p.Configured))
        {
            var health = await db.ProviderHealth.AsNoTracking().FirstOrDefaultAsync(x => x.ProviderId == provider.Id, cancellationToken);
            if (HealthRules.IsDue(health, clock.UtcNow, TimeSpan.FromMinutes(minutes))) await coordinator.RunAsync(provider.Id, cancellationToken);
        }
    }
}
