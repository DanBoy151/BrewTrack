using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BrewTrack.Api.Competitions;

/// <summary>A deadline that may need a reminder, before it is compared with the notifications that already exist.</summary>
public sealed record DeadlineCandidate(string Kind, string SourceType, Guid SourceId, DateOnly Due, string Title, string? Detail);

/// <summary>
/// Creates the deadline notifications (Architecture, section on notifications). A reminder is created when a deadline is within the
/// lead time (default 7 days, V17) and has not passed, once per deadline and date: an edited date is a new deadline and gets its own
/// (V21), and a deadline that passed is never created afterwards (V23). Running it twice changes nothing the second time.
/// </summary>
public sealed class NotificationEvaluator(BrewTrackDb db, CompetitionSupport support, SettingsService settings, BrewSupport brews, IClock clock)
{
    // One evaluation at a time in this process, so the scheduler and a page load cannot both add the same reminder.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <returns>How many notifications were created.</returns>
    public async Task<int> EvaluateAsync(CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            var today = await brews.TodayAsync(cancellationToken);
            var lead = await settings.GetIntAsync("notifications.lead_days", cancellationToken);
            var due = (await CandidatesAsync(cancellationToken)).Where(c => CompetitionRules.IsInLeadWindow(c.Due, today, lead)).ToList();
            if (due.Count == 0) return 0;

            var earliest = due.Min(c => c.Due);
            var existing = (await db.Notifications.AsNoTracking().Where(n => n.DueDate >= earliest)
                    .Select(n => new { n.Kind, n.SourceId, n.DueDate }).ToListAsync(cancellationToken))
                .Select(n => (n.Kind, n.SourceId, n.DueDate)).ToHashSet();

            var now = RowJson.Micro(clock.UtcNow);
            var created = 0;
            foreach (var c in due.Where(c => !existing.Contains((c.Kind, c.SourceId, c.Due))))
            {
                db.Notifications.Add(new NotificationRow
                {
                    Id = Guid.CreateVersion7(), Kind = c.Kind, SourceType = c.SourceType, SourceId = c.SourceId, DueDate = c.Due,
                    Title = c.Title, Detail = c.Detail, CreatedAt = now,
                });
                created++;
            }
            if (created > 0) await db.SaveChangesAsync(cancellationToken);
            return created;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Every dated thing that can remind: competitions, the end of each scheduled brew's fermenter block, and open keg loans.</summary>
    public async Task<IReadOnlyList<DeadlineCandidate>> CandidatesAsync(CancellationToken cancellationToken)
    {
        var list = new List<DeadlineCandidate>();
        var (condition, brew) = await support.LeadsAsync(cancellationToken);

        foreach (var c in await db.Competitions.AsNoTracking().Where(x => x.RetiredAt == null).ToListAsync(cancellationToken))
        {
            var chain = CompetitionRules.ResolveChain(c, condition, brew);
            Add(list, NotificationKinds.BrewBy, NotificationSources.Competition, c.Id, chain.BrewBy, d => $"Brew by {d} for {c.Name}", c.Name);
            Add(list, NotificationKinds.ConditionBy, NotificationSources.Competition, c.Id, chain.ConditionBy, d => $"Condition by {d} for {c.Name}", c.Name);
            Add(list, NotificationKinds.EntryDeadline, NotificationSources.Competition, c.Id, c.EntryDeadline, d => $"Entries close {d} for {c.Name}", c.Name);
            Add(list, NotificationKinds.ShippingDeadline, NotificationSources.Competition, c.Id, c.ShippingDeadline, d => $"Ship by {d} for {c.Name}", c.Name);
        }

        // Package-by is the end of the fermenter block (V20): the last day of its final week.
        foreach (var b in await db.Brews.AsNoTracking().Where(x => x.DeletedAt == null && x.FermenterId != null).ToListAsync(cancellationToken))
        {
            if (b.Slot is not { } slot) continue;
            Add(list, NotificationKinds.PackageBy, NotificationSources.Brew, b.Id, slot.EndWeek.AddDays(-1), d => $"Package {b.Name} by {d}", b.Name);
        }

        var kegNames = await db.Kegs.AsNoTracking().ToDictionaryAsync(k => k.Id, k => k.Name, cancellationToken);
        foreach (var loan in await db.KegLoans.AsNoTracking().Where(x => x.ReturnedOn == null).ToListAsync(cancellationToken))
        {
            var keg = kegNames.GetValueOrDefault(loan.KegId, "A keg");
            Add(list, NotificationKinds.KegLoanReturn, NotificationSources.KegLoan, loan.Id, loan.ExpectedReturn, d => $"{keg} is due back {d}", $"Out with {loan.Borrower}");
        }
        return list;
    }

    private static void Add(List<DeadlineCandidate> list, string kind, string sourceType, Guid id, DateOnly? date, Func<string, string> title, string? detail)
    {
        if (date is { } d) list.Add(new DeadlineCandidate(kind, sourceType, id, d, title(d.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)), detail));
    }
}

/// <summary>Lists notifications and marks them shown. Both look at the deadlines first, so a deadline that came into range while the app was closed is there on the next open (V17).</summary>
public sealed class NotificationService(BrewTrackDb db, NotificationEvaluator evaluator, BrewSupport brews, IClock clock)
{
    public async Task<IReadOnlyList<NotificationDto>> ListAsync(bool popupsOnly, CancellationToken cancellationToken)
    {
        await evaluator.EvaluateAsync(cancellationToken);
        var today = await brews.TodayAsync(cancellationToken);
        var rows = await db.Notifications.AsNoTracking().ToListAsync(cancellationToken);
        var dtos = rows.Select(r => NotificationDto.From(r, today));
        if (popupsOnly) dtos = dtos.Where(d => d.PopUp);
        // Coming up first, soonest on top, then the ones that have passed, most recent first.
        return dtos.OrderBy(d => d.Passed).ThenBy(d => d.Passed ? 0 : d.DueDate.DayNumber).ThenByDescending(d => d.Passed ? d.DueDate.DayNumber : 0)
            .ThenBy(d => d.Title, StringComparer.Ordinal).ToList();
    }

    /// <summary>Marks notifications as shown, so the pop-up appears once. Ids already shown, or unknown, are ignored.</summary>
    public async Task<int> MarkShownAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        var now = RowJson.Micro(clock.UtcNow);
        var rows = await db.Notifications.Where(n => ids.Contains(n.Id) && n.ShownAt == null).ToListAsync(cancellationToken);
        foreach (var row in rows) row.ShownAt = now;
        if (rows.Count > 0) await db.SaveChangesAsync(cancellationToken);
        return rows.Count;
    }
}

public sealed class NotificationOptions
{
    public const string Section = "Notifications";

    public bool SchedulerEnabled { get; set; } = true;

    /// <summary>How often the evaluator runs on its own.</summary>
    public int CheckMinutes { get; set; } = 15;
}

/// <summary>Runs the evaluator on a timer, so reminders exist before anyone opens the app. It also runs when notifications are read.</summary>
public sealed class NotificationScheduler(IServiceScopeFactory scopes, IOptions<NotificationOptions> options, ILogger<NotificationScheduler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.SchedulerEnabled) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var created = await scope.ServiceProvider.GetRequiredService<NotificationEvaluator>().EvaluateAsync(stoppingToken);
                if (created > 0) logger.LogInformation("Created {Count} deadline notification(s).", created);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogError(error, "The notification scheduler hit a problem and will try again.");
            }
            await Task.Delay(TimeSpan.FromMinutes(Math.Max(1, options.Value.CheckMinutes)), stoppingToken);
        }
    }
}
