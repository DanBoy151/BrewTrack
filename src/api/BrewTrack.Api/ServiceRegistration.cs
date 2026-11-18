using System.Text.Json;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Audit;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Export;
using BrewTrack.Api.Platform.Settings;
using BrewTrack.Api.Platform.Undo;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api;

public static class ServiceRegistration
{
    /// <summary>
    /// Registers everything. Configuration is read when a service is first created, not here, so values supplied
    /// later (by the test host or by environment variables) are honoured.
    /// </summary>
    public static IServiceCollection AddBrewTrack(this IServiceCollection services)
    {
        services.AddDbContext<BrewTrackDb>((sp, options) =>
        {
            var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString("Default")
                ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.");
            options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention();
        });

        services.TryAddSingletonClock();
        services.AddMemoryCache();
        services.AddOptions<BackupOptions>().BindConfiguration("Backup");

        // Platform: settings
        services.AddSingleton(sp =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            var zone = configuration["Platform:DefaultTimeZone"]
                ?? Environment.GetEnvironmentVariable("TZ")
                ?? TimeZoneInfo.Local.Id;
            return new SettingsCatalog(zone);
        });
        services.AddScoped<SettingsService>();
        services.AddScoped<ICommandHandler<PatchSettingsCommand, Dictionary<string, JsonElement>>, PatchSettingsHandler>();
        services.AddScoped<IValidator<PatchSettingsCommand>, PatchSettingsValidator>();

        // Platform: command pipeline, audit, undo
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        services.AddScoped<IAuditStore, EfAuditStore>();
        services.AddScoped<CommandExecutor>();
        services.AddScoped<HistoryService>();
        services.AddScoped<ICommandHandler<UndoCommand, UndoResult>, UndoHandler>();
        services.AddScoped<IEntityUndoHandler, SettingUndoHandler>();

        // Platform: export and import. Each module registers its tables after the ones it depends on.
        services.AddSingleton<IExportTable, AuditLogExportTable>();
        services.AddScoped<ExportService>();
        services.AddScoped<ImportService>();

        return services;
    }

    private static void TryAddSingletonClock(this IServiceCollection services)
    {
        if (!services.Any(d => d.ServiceType == typeof(IClock))) services.AddSingleton<IClock, SystemClock>();
    }
}
