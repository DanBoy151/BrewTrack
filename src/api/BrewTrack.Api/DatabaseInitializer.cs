using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Settings;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api;

public static class DatabaseInitializer
{
    /// <summary>
    /// Applies migrations and seeds the default settings (API Outline and Architecture section 9: migrations run on start).
    /// Retries for a while, because the database container may still be starting.
    /// </summary>
    public static async Task InitialiseAsync(IServiceProvider services, ILogger logger, CancellationToken cancellationToken = default)
    {
        const int attempts = 20;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var scope = services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<BrewTrackDb>();
                await db.Database.MigrateAsync(cancellationToken);
                await scope.ServiceProvider.GetRequiredService<SettingsService>().EnsureDefaultsAsync(cancellationToken);
                return;
            }
            catch (Exception e) when (attempt < attempts && e is not OperationCanceledException)
            {
                logger.LogWarning("Database not ready (attempt {Attempt} of {Attempts}): {Message}", attempt, attempts, e.Message);
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }
    }
}
