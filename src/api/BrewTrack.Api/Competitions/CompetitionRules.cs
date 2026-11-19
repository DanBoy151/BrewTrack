namespace BrewTrack.Api.Competitions;

/// <summary>The deadline chain for one competition: what the app proposes and what applies (V6, V21).</summary>
public sealed record ResolvedChain(
    DateOnly? ProposedConditionBy, DateOnly? ConditionBy, bool ConditionByIsManual,
    DateOnly? ProposedBrewBy, DateOnly? BrewBy, bool BrewByIsManual);

/// <summary>Points for each medal, from the <c>competition.boty_points</c> setting (C2).</summary>
public sealed record BotyPoints(int Gold, int Silver, int Bronze)
{
    public static readonly BotyPoints Default = new(3, 2, 1);

    public int For(string? medal) => medal switch
    {
        Medals.Gold => Gold,
        Medals.Silver => Silver,
        Medals.Bronze => Bronze,
        _ => 0,
    };
}

/// <summary>The pure rules of the competitions module, kept apart from the database so they can be tested directly.</summary>
public static class CompetitionRules
{
    /// <summary>
    /// Works out the deadline chain. Condition-by is the shipping deadline minus its lead, and brew-by is condition-by minus its
    /// lead (V6: shipping is the anchor). A date the user typed (manual) is used as it is and never recalculated (V21), and a
    /// calculated brew-by follows whichever condition-by applies. Without a shipping deadline nothing can be calculated.
    /// </summary>
    public static ResolvedChain ResolveChain(
        DateOnly? shipping, DateOnly? storedConditionBy, bool conditionManual, DateOnly? storedBrewBy, bool brewManual,
        int conditionLeadWeeks, int brewLeadWeeks)
    {
        var proposedCondition = shipping?.AddDays(-7 * conditionLeadWeeks);
        var condition = conditionManual ? storedConditionBy : proposedCondition;
        var proposedBrew = condition?.AddDays(-7 * brewLeadWeeks);
        var brew = brewManual ? storedBrewBy : proposedBrew;
        return new ResolvedChain(proposedCondition, condition, conditionManual, proposedBrew, brew, brewManual);
    }

    public static ResolvedChain ResolveChain(CompetitionRow row, int conditionLeadWeeks, int brewLeadWeeks) =>
        ResolveChain(row.ShippingDeadline, row.ConditionBy, row.ConditionByIsManual, row.BrewBy, row.BrewByIsManual, conditionLeadWeeks, brewLeadWeeks);

    /// <summary>
    /// The Brewer of the Year season a competition belongs to (C10: the calendar year): the year it is judged, else the year of its
    /// shipping deadline, else its entry deadline, else the year it was added.
    /// </summary>
    public static int SeasonYear(CompetitionRow row) =>
        (row.JudgingDate ?? row.ShippingDeadline ?? row.EntryDeadline)?.Year ?? row.CreatedAt.UtcDateTime.Year;

    /// <summary>The week (Monday) a date falls in, for placing a marker on the calendar.</summary>
    public static DateOnly WeekOf(DateOnly date) => Common.IsoWeek.MondayOf(date);

    /// <summary>
    /// Whether a notification for a deadline should exist now: the deadline is today or later, and within the lead time.
    /// A deadline that has passed never gets a new one (V23), and one further off than the lead is not due yet (V17).
    /// </summary>
    public static bool IsInLeadWindow(DateOnly due, DateOnly today, int leadDays) =>
        due >= today && due.DayNumber - today.DayNumber <= leadDays;

    /// <summary>Whether a notification is still worth a pop-up: not yet shown, and its deadline has not passed (V23).</summary>
    public static bool IsPopupDue(DateTimeOffset? shownAt, DateOnly due, DateOnly today) => shownAt is null && due >= today;

    public static (int Gold, int Silver, int Bronze) Count(IEnumerable<string?> medals)
    {
        int gold = 0, silver = 0, bronze = 0;
        foreach (var medal in medals)
        {
            switch (medal)
            {
                case Medals.Gold: gold++; break;
                case Medals.Silver: silver++; break;
                case Medals.Bronze: bronze++; break;
            }
        }
        return (gold, silver, bronze);
    }

    public static int Points(IEnumerable<string?> medals, BotyPoints points) => medals.Sum(points.For);
}
