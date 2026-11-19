using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Competitions;
using BrewTrack.Api.Integrations;
using BrewTrack.Api.Kegs;
using BrewTrack.Api.Taps;

namespace BrewTrack.Api.Dashboard;

/// <summary>The windows the home screen looks at. Pure, so a fake date is all a test needs.</summary>
public static class DashboardRules
{
    /// <summary>This week and the next four (the calendar widget).</summary>
    public const int CalendarWeeks = 5;

    /// <summary>A keg is "empty soon" when it should run out this week or in the next two.</summary>
    public const int EmptySoonWeeks = 2;

    /// <summary>Competition deadlines are shown for the next 60 days, plus anything overdue in the current week.</summary>
    public const int DeadlineDays = 60;

    /// <summary>The first and last Monday shown (the last is inclusive, as the calendar read model takes it).</summary>
    public static (DateOnly From, DateOnly To) CalendarRange(DateOnly currentMonday) => (currentMonday, currentMonday.AddDays(7 * (CalendarWeeks - 1)));

    /// <summary>From today up to, and not including, the day after the window.</summary>
    public static (DateOnly From, DateOnly ToExclusive) DeadlineRange(DateOnly today) => (today, today.AddDays(DeadlineDays + 1));

    /// <summary>
    /// Runs one section. A failure becomes an unavailable section with a plain message; the details go to the log. Cancellation
    /// is not a failure and still stops the request.
    /// </summary>
    public static async Task<Section<T>> RunAsync<T>(string name, Func<Task<T>> build, ILogger logger) where T : class
    {
        try
        {
            return Section<T>.Of(await build());
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogError(error, "The dashboard could not build its {Section} section.", name);
            return Section<T>.Failed($"The {name} could not be read just now.");
        }
    }
}

/// <summary>Composes the home screen from the module read models (stage 6). Each section is built on its own.</summary>
public sealed class DashboardService(
    IClock clock, BrewSupport brewSupport, BrewReader brews, TapReader taps, KegReader kegs, CompetitionReader competitions,
    IntegrationReader integrations, SyncCoordinator sync, ILogger<DashboardService> logger)
{
    public async Task<DashboardResponse> GetAsync(CancellationToken ct)
    {
        var today = await brewSupport.TodayAsync(ct);
        var monday = IsoWeek.MondayOf(today);
        var (from, to) = DashboardRules.CalendarRange(monday);
        var (deadlineFrom, deadlineTo) = DashboardRules.DeadlineRange(today);

        // The sections share one database context, which does one thing at a time, so they run in turn.
        var providers = await DashboardRules.RunAsync<IReadOnlyList<ProviderStatus>>("provider status", async () => await sync.AllAsync(ct), logger);
        var calendar = await DashboardRules.RunAsync("calendar", () => brews.GetCalendarAsync(from, to, false, ct), logger);
        var tapBoard = await DashboardRules.RunAsync("tap board", () => taps.GetBoardAsync(false, ct), logger);
        var kegWidget = await DashboardRules.RunAsync("kegs", async () => new KegsWidget(
            await kegs.EmptySoonAsync(DashboardRules.EmptySoonWeeks, ct),
            await kegs.ListLoansAsync(true, null, null, ct),
            DashboardRules.EmptySoonWeeks), logger);
        var competitionWidget = await DashboardRules.RunAsync("competitions", async () => new CompetitionsWidget(
            await competitions.MarkersAsync(deadlineFrom, deadlineTo, ct),
            await competitions.BotyAsync(null, ct),
            deadlineFrom, deadlineTo.AddDays(-1)), logger);
        var batches = await DashboardRules.RunAsync("batches", async () => new BatchesWidget(await integrations.ListCurrentAsync(ct)), logger);

        return new DashboardResponse(clock.UtcNow, today, monday, providers, calendar, tapBoard, kegWidget, competitionWidget, batches);
    }
}
