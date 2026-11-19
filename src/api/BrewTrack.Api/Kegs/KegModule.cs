using System.Text.Json.Nodes;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Export;
using BrewTrack.Api.Platform.Rows;
using BrewTrack.Api.Platform.Undo;
using BrewTrack.Api.Taps;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Kegs;

/// <summary>
/// Everything the kegs and taps modules register: handlers, validators, undo handlers and export tables.
/// Export tables are registered parent first, because that is the order an import inserts them in.
/// </summary>
public static class KegModule
{
    public static IServiceCollection AddKegsAndTaps(this IServiceCollection services)
    {
        services.AddScoped<KegSupport>();
        services.AddScoped<KegReader>();
        services.AddScoped<TapSupport>();
        services.AddScoped<TapReader>();

        services.AddScoped<KegValidators>();
        services.AddScoped<TapValidators>();
        AddValidators<KegValidators>(services,
            typeof(CreateKegCommand), typeof(UpdateKegCommand), typeof(RetireKegCommand), typeof(RestoreKegCommand),
            typeof(ReorderKegsCommand), typeof(CreateFillCommand), typeof(SplitBrewFillsCommand), typeof(UpdateFillCommand),
            typeof(EmptyFillCommand), typeof(DeleteFillCommand), typeof(LoanKegCommand), typeof(UpdateLoanCommand), typeof(ReturnLoanCommand));
        AddValidators<TapValidators>(services,
            typeof(CreateLookupCommand), typeof(UpdateLookupCommand), typeof(RetireLookupCommand), typeof(RestoreLookupCommand),
            typeof(ReorderLookupCommand), typeof(CreateTapCommand), typeof(UpdateTapCommand), typeof(RetireTapCommand),
            typeof(RestoreTapCommand), typeof(ReorderTapsCommand), typeof(AssignKegToTapCommand), typeof(ClearTapCommand),
            typeof(AddQueueItemCommand), typeof(UpdateQueueItemCommand), typeof(ReorderQueueCommand), typeof(RemoveQueueItemCommand));

        services.AddScoped<ICommandHandler<CreateKegCommand, KegDto>, CreateKegHandler>();
        services.AddScoped<ICommandHandler<UpdateKegCommand, KegDto>, UpdateKegHandler>();
        services.AddScoped<ICommandHandler<RetireKegCommand, KegDto>, RetireKegHandler>();
        services.AddScoped<ICommandHandler<RestoreKegCommand, KegDto>, RestoreKegHandler>();
        services.AddScoped<ICommandHandler<ReorderKegsCommand, IReadOnlyList<KegDto>>, ReorderKegsHandler>();
        services.AddScoped<ICommandHandler<CreateFillCommand, KegFillDto>, CreateFillHandler>();
        services.AddScoped<ICommandHandler<SplitBrewFillsCommand, IReadOnlyList<KegFillDto>>, SplitBrewFillsHandler>();
        services.AddScoped<ICommandHandler<UpdateFillCommand, KegFillDto>, UpdateFillHandler>();
        services.AddScoped<ICommandHandler<EmptyFillCommand, KegFillDto>, EmptyFillHandler>();
        services.AddScoped<ICommandHandler<DeleteFillCommand, KegFillDto>, DeleteFillHandler>();
        services.AddScoped<ICommandHandler<LoanKegCommand, KegLoanDto>, LoanKegHandler>();
        services.AddScoped<ICommandHandler<UpdateLoanCommand, KegLoanDto>, UpdateLoanHandler>();
        services.AddScoped<ICommandHandler<ReturnLoanCommand, KegLoanDto>, ReturnLoanHandler>();

        services.AddScoped<ICommandHandler<CreateLookupCommand, LookupDto>, CreateLookupHandler>();
        services.AddScoped<ICommandHandler<UpdateLookupCommand, LookupDto>, UpdateLookupHandler>();
        services.AddScoped<ICommandHandler<RetireLookupCommand, LookupDto>, RetireLookupHandler>();
        services.AddScoped<ICommandHandler<RestoreLookupCommand, LookupDto>, RestoreLookupHandler>();
        services.AddScoped<ICommandHandler<ReorderLookupCommand, IReadOnlyList<LookupDto>>, ReorderLookupHandler>();
        services.AddScoped<ICommandHandler<CreateTapCommand, TapDto>, CreateTapHandler>();
        services.AddScoped<ICommandHandler<UpdateTapCommand, TapDto>, UpdateTapHandler>();
        services.AddScoped<ICommandHandler<RetireTapCommand, TapDto>, RetireTapHandler>();
        services.AddScoped<ICommandHandler<RestoreTapCommand, TapDto>, RestoreTapHandler>();
        services.AddScoped<ICommandHandler<ReorderTapsCommand, IReadOnlyList<TapDto>>, ReorderTapsHandler>();
        services.AddScoped<ICommandHandler<AssignKegToTapCommand, AssignResult>, AssignKegToTapHandler>();
        services.AddScoped<ICommandHandler<ClearTapCommand, ClearResult>, ClearTapHandler>();
        services.AddScoped<ICommandHandler<AddQueueItemCommand, QueueItemDto>, AddQueueItemHandler>();
        services.AddScoped<ICommandHandler<UpdateQueueItemCommand, QueueItemDto>, UpdateQueueItemHandler>();
        services.AddScoped<ICommandHandler<ReorderQueueCommand, IReadOnlyList<QueueItemDto>>, ReorderQueueHandler>();
        services.AddScoped<ICommandHandler<RemoveQueueItemCommand, QueueItemDto>, RemoveQueueItemHandler>();

        AddUndo(services);
        AddExport(services);
        return services;
    }

    /// <summary>Points each command's <c>IValidator&lt;T&gt;</c> at the one class that implements them all.</summary>
    private static void AddValidators<TValidators>(IServiceCollection services, params Type[] commands) where TValidators : class
    {
        foreach (var command in commands)
            services.AddScoped(typeof(IValidator<>).MakeGenericType(command), sp => sp.GetRequiredService<TValidators>());
    }

    private static void AddUndo(IServiceCollection services)
    {
        AddUndo(services, new RowUndoSpec<KegRow>("keg", k => k.Name, "retired_at", async (db, record) =>
        {
            if (record.Before is null &&
                (await db.KegFills.AnyAsync(x => x.KegId == record.EntityId) || await db.KegLoans.AnyAsync(x => x.KegId == record.EntityId)))
                return "Fills or loans have been recorded for this keg since.";
            return await RowGuards.NameClash<KegRow>(db, record, "keg");
        }));

        AddUndo(services, new RowUndoSpec<KegFillRow>("keg_fill", _ => "This fill", null, async (db, record) =>
        {
            if (record.Before is null)
            {
                if (await db.TapAssignments.AnyAsync(x => x.KegFillId == record.EntityId)) return "It has been on a tap since.";
                if (await db.TapQueueItems.AnyAsync(x => x.KegFillId == record.EntityId)) return "A tap queue refers to it.";
            }
            if (record.After is null && !await db.Kegs.AnyAsync(x => x.Id == Guid.Parse(record.Before!["keg_id"]!.GetValue<string>())))
                return "The keg no longer exists.";
            return null;
        }));

        AddUndo(services, new RowUndoSpec<KegLoanRow>("keg_loan", l => $"The loan to {l.Borrower}", null, async (db, record) =>
        {
            // Undoing a return reopens the loan, which is only possible while the keg has no other open loan.
            if (record.Before?["returned_on"] is null && record.After?["returned_on"] is not null)
            {
                var kegId = Guid.Parse(record.After["keg_id"]!.GetValue<string>());
                if (await db.KegLoans.AnyAsync(x => x.KegId == kegId && x.ReturnedOn == null && x.Id != record.EntityId))
                    return "The keg has been loaned out again since.";
            }
            return null;
        }));

        AddUndo(services, new RowUndoSpec<TapLocationRow>("tap_location", r => r.Name, "retired_at", async (db, record) =>
        {
            if (record.Before is null && await db.Taps.AnyAsync(x => x.LocationId == record.EntityId)) return "Taps have been added here since.";
            return await RowGuards.NameClash<TapLocationRow>(db, record, "location");
        }));

        AddUndo(services, new RowUndoSpec<TapTypeRow>("tap_type", r => r.Name, "retired_at", async (db, record) =>
        {
            if (record.Before is null && await db.Taps.AnyAsync(x => x.TypeId == record.EntityId)) return "Taps use this type now.";
            return await RowGuards.NameClash<TapTypeRow>(db, record, "type");
        }));

        AddUndo(services, new RowUndoSpec<TapRow>("tap", t => t.Name, "retired_at", async (db, record) =>
        {
            if (record.Before is null &&
                (await db.TapAssignments.AnyAsync(x => x.TapId == record.EntityId) || await db.TapQueueItems.AnyAsync(x => x.TapId == record.EntityId)))
                return "Kegs or queue items have been added to this tap since.";
            return await RowGuards.NameClash<TapRow>(db, record, "tap");
        }));

        AddUndo(services, new RowUndoSpec<TapAssignmentRow>("tap_assignment", _ => "This keg on the tap", null, async (db, record) =>
        {
            // Undoing the end of an assignment puts the keg back on the tap, so neither the tap nor the keg may be in use.
            if (record.Before?["to_at"] is null && record.After?["to_at"] is not null)
            {
                var tapId = Guid.Parse(record.After["tap_id"]!.GetValue<string>());
                var fillId = Guid.Parse(record.After["keg_fill_id"]!.GetValue<string>());
                if (await db.TapAssignments.AnyAsync(x => x.ToAt == null && x.Id != record.EntityId && (x.TapId == tapId || x.KegFillId == fillId)))
                    return "The tap or the keg has something else on it now.";
            }
            return null;
        }));

        AddUndo(services, new RowUndoSpec<TapQueueItemRow>("tap_queue_item", _ => "This queue item", null, async (db, record) =>
        {
            // Putting a removed item back needs its place in the queue to be free.
            if (record.After is null)
            {
                var tapId = Guid.Parse(record.Before!["tap_id"]!.GetValue<string>());
                var order = record.Before["sort_order"]!.GetValue<int>();
                if (await db.TapQueueItems.AnyAsync(x => x.TapId == tapId && x.SortOrder == order)) return "The queue has changed since.";
            }
            return null;
        }));
    }

    private static void AddUndo<T>(IServiceCollection services, RowUndoSpec<T> spec) where T : class, IRow, new() =>
        services.AddScoped<IEntityUndoHandler>(sp => new RowUndoHandler<T>(sp.GetRequiredService<BrewTrackDb>(), spec));

    private static void AddExport(IServiceCollection services)
    {
        services.AddSingleton<IExportTable>(new RowExportTable<KegRow>("keg",
            q => q.OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt),
            (row, label, problems) => { if (Number(row, "volume_l") <= 0) problems.Add($"{label}.volume_l must be more than 0."); },
            (rows, problems) => RowRules.CheckActiveNamesUnique(rows, "keg", problems)));

        services.AddSingleton<IExportTable>(new RowExportTable<KegFillRow>("keg_fill",
            q => q.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id),
            (row, label, problems) =>
            {
                if (Number(row, "volume_l") <= 0) problems.Add($"{label}.volume_l must be more than 0.");
                if (row["brew_id"] is null && row["label"] is null) problems.Add($"{label} needs a brew_id or a label.");
                var status = Text(row, "status");
                if (!FillStatus.IsValid(status)) problems.Add($"{label}.status must be planned, filled or emptied.");
                if ((status == FillStatus.Emptied) != (row["emptied_week"] is not null))
                    problems.Add($"{label} is emptied exactly when it has an emptied_week.");
                var filled = Text(row, "filled_week");
                foreach (var column in new[] { "expected_empty_week", "emptied_week" })
                {
                    if (Text(row, column) is { } value && string.CompareOrdinal(value, filled) < 0)
                        problems.Add($"{label}.{column} is before filled_week.");
                }
            }));

        services.AddSingleton<IExportTable>(new RowExportTable<KegLoanRow>("keg_loan",
            q => q.OrderBy(x => x.DateOut).ThenBy(x => x.CreatedAt),
            (row, label, problems) =>
            {
                var dateOut = Text(row, "date_out")!;
                if (string.CompareOrdinal(Text(row, "expected_return")!, dateOut) < 0) problems.Add($"{label}.expected_return is before date_out.");
                if (Text(row, "returned_on") is { } returned && string.CompareOrdinal(returned, dateOut) < 0)
                    problems.Add($"{label}.returned_on is before date_out.");
            },
            (rows, problems) =>
            {
                var open = new HashSet<string>();
                foreach (var node in rows)
                {
                    if (node is JsonObject r && r["returned_on"] is null && !open.Add(Text(r, "keg_id")!))
                        problems.Add($"keg_loan: keg {Text(r, "keg_id")} has more than one open loan.");
                }
            }));

        services.AddSingleton<IExportTable>(new RowExportTable<TapLocationRow>("tap_location",
            q => q.OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt), null,
            (rows, problems) => RowRules.CheckActiveNamesUnique(rows, "tap_location", problems)));

        services.AddSingleton<IExportTable>(new RowExportTable<TapTypeRow>("tap_type",
            q => q.OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt), null,
            (rows, problems) => RowRules.CheckActiveNamesUnique(rows, "tap_type", problems)));

        services.AddSingleton<IExportTable>(new RowExportTable<TapRow>("tap",
            q => q.OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt), null,
            (rows, problems) => RowRules.CheckActiveNamesUnique(rows, "tap", problems)));

        services.AddSingleton<IExportTable>(new RowExportTable<TapAssignmentRow>("tap_assignment",
            q => q.OrderBy(x => x.FromAt).ThenBy(x => x.Id),
            (row, label, problems) =>
            {
                if (Text(row, "to_at") is { } to && string.CompareOrdinal(to, Text(row, "from_at")) < 0) problems.Add($"{label}.to_at is before from_at.");
            },
            (rows, problems) =>
            {
                var taps = new HashSet<string>();
                var fills = new HashSet<string>();
                foreach (var node in rows)
                {
                    if (node is not JsonObject r || r["to_at"] is not null) continue;
                    if (!taps.Add(Text(r, "tap_id")!)) problems.Add($"tap_assignment: tap {Text(r, "tap_id")} has more than one keg on it.");
                    if (!fills.Add(Text(r, "keg_fill_id")!)) problems.Add($"tap_assignment: fill {Text(r, "keg_fill_id")} is on more than one tap.");
                }
            }));

        services.AddSingleton<IExportTable>(new RowExportTable<TapQueueItemRow>("tap_queue_item",
            q => q.OrderBy(x => x.TapId).ThenBy(x => x.SortOrder), null,
            (rows, problems) =>
            {
                var places = new HashSet<string>();
                foreach (var node in rows)
                {
                    if (node is JsonObject r && !places.Add($"{Text(r, "tap_id")}|{r["sort_order"]}"))
                        problems.Add($"tap_queue_item: two items share place {r["sort_order"]} in the queue of tap {Text(r, "tap_id")}.");
                }
            }));
    }

    private static double Number(JsonObject row, string name) => row[name]!.GetValue<double>();

    private static string? Text(JsonObject row, string name) => row[name]?.GetValue<string>();
}

/// <summary>Checks the generic undo guards share.</summary>
internal static class RowGuards
{
    /// <summary>Restoring a row that was active would clash with another active row now using its name.</summary>
    public static async Task<string?> NameClash<T>(BrewTrackDb db, AuditRecord record, string noun) where T : class, IRetirable
    {
        if (record.Before is not { } before || before["retired_at"] is not null) return null;
        var name = before["name"]!.GetValue<string>().ToLowerInvariant();
        var clash = await db.Set<T>().AnyAsync(x => x.RetiredAt == null && x.Id != record.EntityId && x.Name.ToLower() == name);
        return clash ? $"Another active {noun} is now called {before["name"]!.GetValue<string>()}." : null;
    }
}
