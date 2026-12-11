using System.Text.Json;
using BrewTrack.Api.Brews;
using BrewTrack.Api.Competitions;
using BrewTrack.Api.Common;
using BrewTrack.Api.Ingredients;
using BrewTrack.Api.Integrations;
using BrewTrack.Api.Kegs;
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
        services.AddSingleton<IImportUpgrader, V1ToV2Upgrader>();
        services.AddSingleton<IImportUpgrader, V2ToV3Upgrader>();
        services.AddScoped<ExportService>();
        services.AddScoped<ImportService>();

        // Brews: fermenters and the brew calendar (stage 1). Export tables are registered parent first.
        services.AddScoped<BrewSupport>();
        services.AddScoped<BrewReader>();
        services.AddScoped<ICommandHandler<CreateFermenterCommand, FermenterDto>, CreateFermenterHandler>();
        services.AddScoped<ICommandHandler<UpdateFermenterCommand, FermenterDto>, UpdateFermenterHandler>();
        services.AddScoped<ICommandHandler<RetireFermenterCommand, FermenterDto>, RetireFermenterHandler>();
        services.AddScoped<ICommandHandler<RestoreFermenterCommand, FermenterDto>, RestoreFermenterHandler>();
        services.AddScoped<ICommandHandler<ReorderFermentersCommand, IReadOnlyList<FermenterDto>>, ReorderFermentersHandler>();
        services.AddScoped<ICommandHandler<CreateBrewCommand, BrewDto>, CreateBrewHandler>();
        services.AddScoped<ICommandHandler<UpdateBrewCommand, BrewDto>, UpdateBrewHandler>();
        services.AddScoped<ICommandHandler<MoveBrewCommand, BrewDto>, MoveBrewHandler>();
        services.AddScoped<ICommandHandler<ResizeBrewCommand, BrewDto>, ResizeBrewHandler>();
        services.AddScoped<ICommandHandler<UnscheduleBrewCommand, BrewDto>, UnscheduleBrewHandler>();
        services.AddScoped<ICommandHandler<DuplicateBrewCommand, BrewDto>, DuplicateBrewHandler>();
        services.AddScoped<ICommandHandler<DeleteBrewCommand, BrewDto>, DeleteBrewHandler>();
        services.AddScoped<ICommandHandler<RestoreBrewCommand, BrewDto>, RestoreBrewHandler>();
        services.AddScoped<IValidator<CreateFermenterCommand>, CreateFermenterValidator>();
        services.AddScoped<IValidator<UpdateFermenterCommand>, UpdateFermenterValidator>();
        services.AddScoped<IValidator<ReorderFermentersCommand>, ReorderFermentersValidator>();
        services.AddScoped<IValidator<RetireFermenterCommand>, VersionedFermenterValidator>();
        services.AddScoped<IValidator<RestoreFermenterCommand>, VersionedFermenterValidator>();
        services.AddScoped<IValidator<CreateBrewCommand>, BrewValidators>();
        services.AddScoped<IValidator<UpdateBrewCommand>, BrewValidators>();
        services.AddScoped<IValidator<MoveBrewCommand>, BrewValidators>();
        services.AddScoped<IValidator<ResizeBrewCommand>, BrewValidators>();
        services.AddScoped<IValidator<UnscheduleBrewCommand>, BrewValidators>();
        services.AddScoped<IValidator<DeleteBrewCommand>, BrewValidators>();
        services.AddScoped<IValidator<RestoreBrewCommand>, BrewValidators>();
        services.AddScoped<IEntityUndoHandler, FermenterUndoHandler>();
        services.AddScoped<IEntityUndoHandler, BrewUndoHandler>();
        services.AddSingleton<IExportTable, FermenterExportTable>();
        services.AddSingleton<IExportTable, BrewExportTable>();

        // Kegs and taps (stage 2).
        services.AddKegsAndTaps();

        // Brewfather and the other providers (stage 3).
        services.AddIntegrations();

        // Competitions, Brewer of the Year and notifications (stage 4).
        services.AddCompetitions();
        services.AddIngredients();
        services.AddScoped<Planning.PlanningReader>();
        services.AddScoped<Dashboard.DashboardService>();

        return services;
    }

    private static void TryAddSingletonClock(this IServiceCollection services)
    {
        if (!services.Any(d => d.ServiceType == typeof(IClock))) services.AddSingleton<IClock, SystemClock>();
    }
}
