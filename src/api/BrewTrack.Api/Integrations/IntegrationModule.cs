using BrewTrack.Api.Integrations.Brewfather;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Export;
using BrewTrack.Api.Platform.Rows;
using BrewTrack.Api.Platform.Undo;
using Microsoft.Extensions.Options;

namespace BrewTrack.Api.Integrations;

/// <summary>Everything stage 3 registers: the providers, the sync, the overlay commands, their undo and the export of overrides.</summary>
public static class IntegrationModule
{
    public static IServiceCollection AddIntegrations(this IServiceCollection services)
    {
        services.AddOptions<BrewfatherOptions>().BindConfiguration(BrewfatherOptions.Section).PostConfigure(o =>
        {
            // The key is read from the environment only, so it never sits in a file that could be committed.
            o.UserId = string.IsNullOrWhiteSpace(o.UserId) ? Environment.GetEnvironmentVariable("BREWFATHER_USER_ID") : o.UserId;
            o.ApiKey = string.IsNullOrWhiteSpace(o.ApiKey) ? Environment.GetEnvironmentVariable("BREWFATHER_API_KEY") : o.ApiKey;
        });
        services.AddOptions<SyncOptions>().BindConfiguration(SyncOptions.Section);

        services.AddSingleton(sp => new RollingHourLimiter(sp.GetRequiredService<IClock>(), sp.GetRequiredService<IOptions<BrewfatherOptions>>().Value.MaxCallsPerHour));
        services.AddHttpClient<BrewfatherClient>((sp, client) =>
            client.Timeout = TimeSpan.FromSeconds(sp.GetRequiredService<IOptions<BrewfatherOptions>>().Value.TimeoutSeconds));

        services.AddSingleton<ISyncProvider, BrewfatherProvider>();
        services.AddSingleton<SyncCoordinator>();
        services.AddSingleton<SyncScheduler>();
        services.AddHostedService(sp => sp.GetRequiredService<SyncScheduler>());

        services.AddScoped<IntegrationReader>();
        services.AddScoped<BrewFromBatch>();
        services.AddScoped<IntegrationValidators>();
        foreach (var command in new[] { typeof(SetOverrideCommand), typeof(KeepOverrideCommand), typeof(ClearOverrideCommand) })
            services.AddScoped(typeof(IValidator<>).MakeGenericType(command), sp => sp.GetRequiredService<IntegrationValidators>());
        services.AddScoped<ICommandHandler<SetOverrideCommand, OverrideDto>, SetOverrideHandler>();
        services.AddScoped<ICommandHandler<KeepOverrideCommand, OverrideDto>, KeepOverrideHandler>();
        services.AddScoped<ICommandHandler<ClearOverrideCommand, OverrideDto>, ClearOverrideHandler>();
        services.AddScoped<ICommandHandler<CreateBrewFromBatchCommand, Brews.BrewDto>, CreateBrewFromBatchHandler>();

        // Undo: an override is the user's data, so its changes can be undone. The cache is not, so it has no handler.
        services.AddScoped<IEntityUndoHandler>(sp => new RowUndoHandler<OverrideRow>(sp.GetRequiredService<BrewTrackDb>(),
            new RowUndoSpec<OverrideRow>("override", o => $"The override of {o.Field}", null, async (db, record) =>
            {
                // Putting a cleared override back is refused if another has been made for the same field since.
                if (record.After is null && record.Before is { } b)
                {
                    var type = b["entity_type"]!.GetValue<string>();
                    var entity = b["entity_id"]!.GetValue<string>();
                    var field = b["field"]!.GetValue<string>();
                    if (await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(
                            db.Overrides, o => o.EntityType == type && o.EntityId == entity && o.Field == field && o.Id != record.EntityId))
                        return "That field has been overridden again since.";
                }
                return null;
            })));

        // Only the overrides are exported. The Brewfather cache re-syncs, so a restore does not need it (Data Model, section 8).
        services.AddSingleton<IExportTable>(new RowExportTable<OverrideRow>("override",
            q => q.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id),
            (row, label, problems) =>
            {
                var type = row["entity_type"]!.GetValue<string>();
                if (!OverrideTargets.IsAllowed(type, row["field"]!.GetValue<string>())) problems.Add($"{label} overrides a field that cannot be overridden.");
            },
            (rows, problems) =>
            {
                var seen = new HashSet<string>();
                foreach (var node in rows)
                {
                    if (node is System.Text.Json.Nodes.JsonObject r && !seen.Add($"{r["entity_type"]}|{r["entity_id"]}|{r["field"]}"))
                        problems.Add($"override: {r["field"]} of {r["entity_id"]} is overridden twice.");
                }
            }));
        return services;
    }
}
