using System.Text.RegularExpressions;
using BrewTrack.Api.Common;

namespace BrewTrack.Api.Brews;

/// <summary>A fermenter, a Monday and a whole number of weeks. The end is exclusive (the Monday after the last week).</summary>
public readonly record struct Slot(Guid FermenterId, DateOnly StartWeek, int DurationWeeks)
{
    public DateOnly EndWeek => StartWeek.AddDays(7 * DurationWeeks);

    /// <summary>Half-open ranges that share a fermenter and intersect. Adjacent weeks do not overlap.</summary>
    public bool Overlaps(Slot other) =>
        FermenterId == other.FermenterId && StartWeek < other.EndWeek && other.StartWeek < EndWeek;
}

/// <summary>Brews that overlap each other in one fermenter, and the weeks in which two or more coincide.</summary>
public sealed record OverlapGroup(Guid FermenterId, IReadOnlyList<Guid> BrewIds, DateOnly FromWeek, DateOnly ToWeek);

/// <summary>The brew rules that need no database (Data Model, sections 4.2 and 4.3). Handlers call these, tests exercise them directly.</summary>
public static partial class BrewRules
{
    public const int MaxDurationWeeks = 520;

    /// <summary>The longest span one calendar request may cover (API Outline, section 5.1).</summary>
    public const int MaxCalendarWeeks = 110;

    /// <summary>The 12-colour starting palette (UI Design, section 14).</summary>
    public static readonly IReadOnlyList<string> Palette =
    [
        "#E9A23B", "#F2D45C", "#7DB87F", "#4FA3A5", "#3F6BB5", "#D987A8",
        "#D9772B", "#A63D2F", "#5B3A2E", "#8A8F98", "#7B5EA7", "#C9B79C",
    ];

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex ColourPattern();

    public static bool IsColour(string? value) => value is not null && ColourPattern().IsMatch(value);

    /// <summary>The palette colour used least so far, earliest in the palette on a tie, so neighbours differ.</summary>
    public static string NextColour(IEnumerable<string> inUse)
    {
        var counts = Palette.ToDictionary(c => c, _ => 0, StringComparer.OrdinalIgnoreCase);
        foreach (var colour in inUse)
        {
            if (counts.ContainsKey(colour)) counts[colour]++;
        }
        return Palette.OrderBy(c => counts[c]).First();
    }

    /// <summary>Ids of the brews whose slots overlap this one. The brew itself is excluded.</summary>
    public static IReadOnlyList<Guid> FindOverlaps(Slot slot, Guid? selfId, IEnumerable<(Guid Id, Slot Slot)> others) =>
        others.Where(o => o.Id != selfId && slot.Overlaps(o.Slot)).Select(o => o.Id).ToList();

    /// <summary>
    /// The first start week at or after the end of the original from which a run of the same length is free
    /// (API Outline, section 5.3, <c>duplicate</c>). Only brews in the same fermenter matter.
    /// </summary>
    public static DateOnly NextFreeStart(Slot original, IEnumerable<Slot> others)
    {
        var inFermenter = others.Where(o => o.FermenterId == original.FermenterId).ToList();
        var start = original.EndWeek;
        while (true)
        {
            var candidate = original with { StartWeek = start };
            if (!inFermenter.Any(o => candidate.Overlaps(o))) return start;
            start = start.AddDays(7);
        }
    }

    /// <summary>Groups of mutually connected overlapping brews per fermenter, with the weeks where two or more coincide.</summary>
    public static IReadOnlyList<OverlapGroup> OverlapGroups(IEnumerable<(Guid Id, Slot Slot)> brews)
    {
        var groups = new List<OverlapGroup>();
        foreach (var byFermenter in brews.GroupBy(b => b.Slot.FermenterId))
        {
            var ordered = byFermenter.OrderBy(b => b.Slot.StartWeek).ThenBy(b => b.Id).ToList();
            var cluster = new List<(Guid Id, Slot Slot)>();
            var clusterEnd = DateOnly.MinValue;
            foreach (var brew in ordered)
            {
                if (cluster.Count > 0 && brew.Slot.StartWeek >= clusterEnd)
                {
                    Flush(byFermenter.Key, cluster, groups);
                    cluster = [];
                }
                cluster.Add(brew);
                if (brew.Slot.EndWeek > clusterEnd || cluster.Count == 1) clusterEnd = brew.Slot.EndWeek;
            }
            Flush(byFermenter.Key, cluster, groups);
        }
        return groups.OrderBy(g => g.FromWeek).ThenBy(g => g.FermenterId).ToList();
    }

    private static void Flush(Guid fermenterId, List<(Guid Id, Slot Slot)> cluster, List<OverlapGroup> into)
    {
        if (cluster.Count < 2) return;
        var from = cluster.Min(b => b.Slot.StartWeek);
        var to = cluster.Max(b => b.Slot.EndWeek);
        DateOnly? first = null, last = null;
        for (var week = from; week < to; week = week.AddDays(7))
        {
            if (cluster.Count(b => b.Slot.StartWeek <= week && week < b.Slot.EndWeek) < 2) continue;
            first ??= week;
            last = week;
        }
        if (first is null) return;
        into.Add(new OverlapGroup(fermenterId, cluster.Select(b => b.Id).ToList(), first.Value, last!.Value));
    }

    /// <summary>
    /// Checks the slot fields of a request: all three or none (<c>SLOT_INCOMPLETE</c>), a Monday (<c>NOT_A_MONDAY</c>),
    /// and a sensible duration. Throws the coded error; returns field messages for the rest.
    /// </summary>
    public static Dictionary<string, string[]> CheckSlot(Guid? fermenterId, DateOnly? startWeek, int? durationWeeks)
    {
        var errors = new Dictionary<string, string[]>();
        var given = new[] { fermenterId is not null, startWeek is not null, durationWeeks is not null };
        if (given.Any(g => g) && !given.All(g => g))
        {
            throw new AppException("SLOT_INCOMPLETE", 400, "Slot is incomplete",
                "Give a fermenter, a start week and a duration together, or none of them.");
        }
        if (startWeek is { } start && !IsoWeek.IsMonday(start))
        {
            throw new AppException("NOT_A_MONDAY", 400, "Weeks start on a Monday",
                $"{start:yyyy-MM-dd} is not a Monday.",
                new Dictionary<string, string[]> { ["startWeek"] = ["Must be a Monday."] });
        }
        if (durationWeeks is { } d && (d < 1 || d > MaxDurationWeeks))
            errors["durationWeeks"] = [$"Must be between 1 and {MaxDurationWeeks} weeks."];
        return errors;
    }

    /// <summary>"W47" for the ISO week of a date, used in warnings and history summaries.</summary>
    public static string WeekLabel(DateOnly date) => $"W{IsoWeek.Of(date).Week:00}";

    /// <summary>"W47" for one week, "W47–W49" for a run.</summary>
    public static string SpanLabel(DateOnly start, int durationWeeks) =>
        durationWeeks <= 1 ? WeekLabel(start) : $"{WeekLabel(start)}–{WeekLabel(start.AddDays(7 * (durationWeeks - 1)))}";
}
