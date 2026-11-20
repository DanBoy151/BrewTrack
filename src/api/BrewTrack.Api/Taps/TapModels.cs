using System.Globalization;
using BrewTrack.Api.Kegs;

namespace BrewTrack.Api.Taps;

// ---- What the API returns -------------------------------------------------------------------------------------

/// <param name="Colour">The card colour of a tap location. Always null for a tap type.</param>
public sealed record LookupDto(Guid Id, string Name, int SortOrder, DateTimeOffset? RetiredAt, string Version, string? Colour = null)
{
    public static LookupDto From(LookupRow r) =>
        new(r.Id, r.Name, r.SortOrder, r.RetiredAt, r.Version.ToString(CultureInfo.InvariantCulture), (r as TapLocationRow)?.Colour);
}

public sealed record TapDto(
    Guid Id, string Name, Guid LocationId, string LocationName, Guid TypeId, string TypeName, int SortOrder, string? Notes,
    DateTimeOffset? RetiredAt, string Version)
{
    public static TapDto From(TapRow r, string locationName, string typeName) => new(
        r.Id, r.Name, r.LocationId, locationName, r.TypeId, typeName, r.SortOrder, r.Notes, r.RetiredAt,
        r.Version.ToString(CultureInfo.InvariantCulture));
}

public sealed record AssignmentDto(Guid Id, Guid TapId, Guid KegFillId, DateTimeOffset FromAt, DateTimeOffset? ToAt)
{
    public static AssignmentDto From(TapAssignmentRow r) => new(r.Id, r.TapId, r.KegFillId, r.FromAt, r.ToAt);
}

public sealed record AssignmentHistoryDto(
    Guid Id, Guid KegFillId, Guid KegId, string KegName, string Beer, string? Colour, DateTimeOffset FromAt, DateTimeOffset? ToAt);

public sealed record QueueItemDto(
    Guid Id, Guid TapId, Guid BrewId, string BeerName, string? Colour, DateOnly? IndicativeDate, Guid? KegFillId, int SortOrder,
    string BrewState, string? Notes, string Version);

/// <summary>What <c>assign</c> did: the assignment it ended on this tap, the one it created, the one it ended on another tap (a move), and the queue item it fulfilled.</summary>
public sealed record AssignResult(
    AssignmentDto? EndedAssignment, AssignmentDto NewAssignment, AssignmentDto? EndedOnOtherTap, Guid? ConsumedQueueItemId);

public sealed record ClearResult(AssignmentDto? EndedAssignment);

public sealed record BoardFill(Guid Id, Guid KegId, string KegName, decimal VolumeL);

public sealed record BoardBeer(Guid? BrewId, string Name, string? Style, string? Colour);

public sealed record BoardCurrent(Guid AssignmentId, DateTimeOffset Since, BoardFill KegFill, BoardBeer Beer, decimal? VolumeRemainingL);

public sealed record BoardTapInfo(Guid Id, string Name, Guid TypeId, string TypeName, string? Notes, DateTimeOffset? RetiredAt, string Version);

public sealed record BoardTap(BoardTapInfo Tap, BoardCurrent? Current, IReadOnlyList<QueueItemDto> Queue);

public sealed record BoardLocation(Guid Id, string Name, string? Colour, DateTimeOffset? RetiredAt, IReadOnlyList<BoardTap> Taps);

public sealed record TapBoardResponse(IReadOnlyList<BoardLocation> Locations);

// ---- What clients send ----------------------------------------------------------------------------------------

public sealed record LookupRequest(string Name, string? Colour = null);

public sealed record LookupUpdateRequest(string Name, string Version, string? Colour = null);

public sealed record TapRequest(string Name, Guid LocationId, Guid TypeId, string? Notes);

public sealed record TapUpdateRequest(string Name, Guid LocationId, Guid TypeId, string? Notes, string Version);

public sealed record TapOrderItem(Guid Id, Guid LocationId);

public sealed record TapOrderRequest(IReadOnlyList<TapOrderItem> Items);

public sealed record AssignRequest(Guid KegFillId, DateTimeOffset? At, bool? MoveFromTap, bool? Replace);

public sealed record ClearRequest(DateTimeOffset? At);

public sealed record QueueAddRequest(Guid BrewId, Guid? KegFillId, DateOnly? IndicativeDate, string? Notes, int? Position);

public sealed record QueueUpdateRequest(Guid? KegFillId, DateOnly? IndicativeDate, string? Notes, Guid? TapId, string Version);

public sealed record QueueOrderRequest(IReadOnlyList<Guid> ItemIds);
