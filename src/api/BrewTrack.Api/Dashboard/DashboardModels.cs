using BrewTrack.Api.Brews;
using BrewTrack.Api.Competitions;
using BrewTrack.Api.Integrations;
using BrewTrack.Api.Kegs;
using BrewTrack.Api.Taps;

namespace BrewTrack.Api.Dashboard;

/// <summary>
/// One widget's data, or the fact that it could not be built. <c>State</c> is <c>ok</c> or <c>unavailable</c>; when it is
/// unavailable, <c>Data</c> is null and <c>Error</c> says why in words. One failing section never blanks the others.
/// </summary>
public sealed record Section<T>(string State, T? Data, string? Error) where T : class
{
    public const string Ok = "ok";
    public const string Unavailable = "unavailable";

    public static Section<T> Of(T data) => new(Ok, data, null);

    public static Section<T> Failed(string error) => new(Unavailable, null, error);
}

public sealed record KegsWidget(IReadOnlyList<EmptySoonDto> EmptySoon, IReadOnlyList<KegLoanDto> Loans, int EmptySoonWeeks);

public sealed record CompetitionsWidget(IReadOnlyList<DeadlineMarker> Deadlines, BotyDto Boty, DateOnly DeadlinesFrom, DateOnly DeadlinesTo);

public sealed record BatchesWidget(IReadOnlyList<CurrentBatchDto> Batches);

/// <summary>The home screen (API Outline, section 11d). Everything here is read from the modules; nothing is stored for it.</summary>
public sealed record DashboardResponse(
    DateTimeOffset GeneratedAt, DateOnly Today, DateOnly CurrentMonday,
    Section<IReadOnlyList<ProviderStatus>> Providers,
    Section<CalendarResponse> Calendar,
    Section<TapBoardResponse> Taps,
    Section<KegsWidget> Kegs,
    Section<CompetitionsWidget> Competitions,
    Section<BatchesWidget> Batches);
