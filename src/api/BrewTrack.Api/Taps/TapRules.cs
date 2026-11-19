using BrewTrack.Api.Brews;

namespace BrewTrack.Api.Taps;

/// <summary>Where a queued beer is in its life, derived from the brew's slot so the board can show whether the beer exists yet (V22).</summary>
public static class BrewStates
{
    public const string Unscheduled = "unscheduled";
    public const string Planned = "planned";
    public const string Fermenting = "fermenting";
    public const string Ready = "ready";
}

/// <summary>The tap rules that need no database (Data Model, sections 6.3 and 6.4).</summary>
public static class TapRules
{
    /// <summary>No slot is unscheduled, a slot that starts after this week is planned, one that has ended is ready, anything else is fermenting.</summary>
    public static string BrewState(Slot? slot, DateOnly currentMonday) => slot switch
    {
        null => BrewStates.Unscheduled,
        { } s when s.StartWeek > currentMonday => BrewStates.Planned,
        { } s when s.EndWeek <= currentMonday => BrewStates.Ready,
        _ => BrewStates.Fermenting,
    };

    /// <summary>
    /// The queue item a new assignment fulfils: the first item in the queue, if it is for the fill's brew and is not
    /// pinned to a different fill. Only the first item counts, so a beer further down the queue is never skipped to.
    /// </summary>
    public static Guid? FulfilledItem(IEnumerable<TapQueueItemRow> queue, Guid? fillBrewId, Guid fillId)
    {
        var first = queue.OrderBy(q => q.SortOrder).FirstOrDefault();
        if (first is null || fillBrewId is null || first.BrewId != fillBrewId) return null;
        return first.KegFillId is null || first.KegFillId == fillId ? first.Id : null;
    }

    /// <summary>The sort orders after moving an item (or inserting a new one) to a position, as 1, 2, 3, … in the new order.</summary>
    public static IReadOnlyList<Guid> InsertAt(IReadOnlyList<Guid> orderedIds, Guid id, int? position)
    {
        var without = orderedIds.Where(x => x != id).ToList();
        var index = position is { } p ? Math.Clamp(p - 1, 0, without.Count) : without.Count;
        without.Insert(index, id);
        return without;
    }

    /// <summary>True when the proposed order lists exactly the current ids, each once.</summary>
    public static bool IsCompleteOrder(IReadOnlyCollection<Guid> current, IReadOnlyCollection<Guid> proposed) =>
        proposed.Count == current.Count && proposed.Distinct().Count() == proposed.Count && proposed.All(current.Contains);
}
