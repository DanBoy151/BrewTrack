using BrewTrack.Api.Brews;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Export;
using BrewTrack.Api.Platform.Rows;
using BrewTrack.Api.Platform.Undo;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Competitions;

/// <summary>Everything stage 4 registers: handlers, validators, undo handlers, export tables, the deadline layer and the notification scheduler.</summary>
public static class CompetitionModule
{
    public static IServiceCollection AddCompetitions(this IServiceCollection services)
    {
        services.AddOptions<NotificationOptions>().BindConfiguration(NotificationOptions.Section);
        services.AddScoped<CompetitionSupport>();
        services.AddScoped<CompetitionReader>();
        services.AddScoped<IDeadlineLayerSource>(sp => sp.GetRequiredService<CompetitionReader>());
        services.AddScoped<NotificationEvaluator>();
        services.AddScoped<NotificationService>();
        services.AddHostedService<NotificationScheduler>();

        services.AddScoped<CompetitionValidators>();
        foreach (var command in new[]
        {
            typeof(CreateCompetitionCommand), typeof(UpdateCompetitionCommand), typeof(RetireCompetitionCommand), typeof(RestoreCompetitionCommand),
            typeof(ResetDeadlinesCommand), typeof(CreateEntryCommand), typeof(UpdateEntryCommand), typeof(RecordResultCommand),
            typeof(RetireEntryCommand), typeof(RestoreEntryCommand), typeof(AddScoresheetCommand), typeof(RemoveScoresheetCommand),
        })
            services.AddScoped(typeof(IValidator<>).MakeGenericType(command), sp => sp.GetRequiredService<CompetitionValidators>());

        services.AddScoped<ICommandHandler<CreateCompetitionCommand, CompetitionDto>, CreateCompetitionHandler>();
        services.AddScoped<ICommandHandler<UpdateCompetitionCommand, CompetitionDto>, UpdateCompetitionHandler>();
        services.AddScoped<ICommandHandler<RetireCompetitionCommand, CompetitionDto>, RetireCompetitionHandler>();
        services.AddScoped<ICommandHandler<RestoreCompetitionCommand, CompetitionDto>, RestoreCompetitionHandler>();
        services.AddScoped<ICommandHandler<ResetDeadlinesCommand, CompetitionDto>, ResetDeadlinesHandler>();
        services.AddScoped<ICommandHandler<CreateEntryCommand, EntryDto>, CreateEntryHandler>();
        services.AddScoped<ICommandHandler<UpdateEntryCommand, EntryDto>, UpdateEntryHandler>();
        services.AddScoped<ICommandHandler<RecordResultCommand, EntryDto>, RecordResultHandler>();
        services.AddScoped<ICommandHandler<RetireEntryCommand, EntryDto>, RetireEntryHandler>();
        services.AddScoped<ICommandHandler<RestoreEntryCommand, EntryDto>, RestoreEntryHandler>();
        services.AddScoped<ICommandHandler<AddScoresheetCommand, ScoresheetDto>, AddScoresheetHandler>();
        services.AddScoped<ICommandHandler<RemoveScoresheetCommand, ScoresheetDto>, RemoveScoresheetHandler>();

        AddUndo(services, new RowUndoSpec<CompetitionRow>("competition", r => r.Name, "retired_at", async (db, record) =>
            record.Before is null && await db.CompetitionEntries.AnyAsync(x => x.CompetitionId == record.EntityId)
                ? "Entries have been added to this competition since." : null));
        AddUndo(services, new RowUndoSpec<CompetitionEntryRow>("competition_entry", _ => "This entry", "retired_at", async (db, record) =>
            record.Before is null && await db.ScoresheetLinks.AnyAsync(x => x.EntryId == record.EntityId)
                ? "Scoresheet links have been added to this entry since." : null));
        AddUndo(services, new RowUndoSpec<ScoresheetLinkRow>("scoresheet_link", _ => "This scoresheet link", null, async (db, record) =>
            record.After is null && !await db.CompetitionEntries.AnyAsync(x => x.Id == Guid.Parse(record.Before!["entry_id"]!.GetValue<string>()))
                ? "The entry no longer exists." : null));

        // Parent first, because an import inserts in this order. Notifications are exported too, so shown pop-ups stay shown after a restore.
        services.AddSingleton<IExportTable>(new RowExportTable<CompetitionRow>("competition", q => q.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)));
        services.AddSingleton<IExportTable>(new RowExportTable<CompetitionEntryRow>("competition_entry", q => q.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)));
        services.AddSingleton<IExportTable>(new RowExportTable<ScoresheetLinkRow>("scoresheet_link", q => q.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)));
        services.AddSingleton<IExportTable>(new RowExportTable<NotificationRow>("notification", q => q.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)));
        return services;
    }

    private static void AddUndo<T>(IServiceCollection services, RowUndoSpec<T> spec) where T : class, IRow, new() =>
        services.AddScoped<IEntityUndoHandler>(sp => new RowUndoHandler<T>(sp.GetRequiredService<BrewTrackDb>(), spec));
}
