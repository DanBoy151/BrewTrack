using BrewTrack.Api.Platform.Rows;

namespace BrewTrack.Api.Competitions;

/// <summary>
/// A competition (Data Model, section 8.2). The shipping deadline is the anchor of the deadline chain. The two derived
/// deadlines are kept with a flag saying whether the user typed them (V21): a typed date is never recalculated.
/// Retired (archived), never deleted, so the medals it gave stay in the tally.
/// </summary>
public sealed class CompetitionRow : IRow, IStamped
{
    public Guid Id { get; set; }

    public string Name { get; set; } = "";

    public string? Location { get; set; }

    public string? Website { get; set; }

    public decimal? EntryFee { get; set; }

    public string? FeeCurrency { get; set; }

    public int? MaxEntries { get; set; }

    public string? ShippingDetails { get; set; }

    /// <summary>Free-text eligibility notes. The styles a competition takes are in <see cref="Categories"/>.</summary>
    public string? EligibleStyles { get; set; }

    /// <summary>The categories the competition judges and the styles in each, as JSON (see <see cref="CompetitionCategories"/>). Null when none are set up.</summary>
    public string? Categories { get; set; }

    public DateOnly? EntryDeadline { get; set; }

    public DateOnly? JudgingDate { get; set; }

    /// <summary>The drop-off deadline, which the derived deadlines count back from (V6).</summary>
    public DateOnly? ShippingDeadline { get; set; }

    public DateOnly? ConditionBy { get; set; }

    public bool ConditionByIsManual { get; set; }

    public DateOnly? BrewBy { get; set; }

    public bool BrewByIsManual { get; set; }

    /// <summary>False for a competition that does not count towards Brewer of the Year (C2: AABC).</summary>
    public bool CountsTowardBoty { get; set; } = true;

    public string? Notes { get; set; }

    public DateTimeOffset? RetiredAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public uint Version { get; set; }
}

/// <summary>One beer entered in one competition. A competition can take several entries and a beer can be in several competitions (C5).</summary>
public sealed class CompetitionEntryRow : IRow, IStamped
{
    public Guid Id { get; set; }

    public Guid CompetitionId { get; set; }

    public Guid BrewId { get; set; }

    public string? Category { get; set; }

    /// <summary>The style within <see cref="Category"/>, when the competition has set its categories up.</summary>
    public string? Style { get; set; }

    public string Status { get; set; } = EntryStatus.Planned;

    /// <summary>gold, silver or bronze. Null when it has not been judged or did not place. A placing does not count differently from a medal (C11).</summary>
    public string? Medal { get; set; }

    public int? Placing { get; set; }

    public decimal? Score { get; set; }

    public string? ResultNotes { get; set; }

    public string? Notes { get; set; }

    /// <summary>A withdrawn entry. It is hidden and does not count, and can be restored.</summary>
    public DateTimeOffset? RetiredAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public uint Version { get; set; }
}

/// <summary>A link to a scoresheet PDF kept elsewhere (V7: Google Drive). Removed outright, since it only makes sense with its entry.</summary>
public sealed class ScoresheetLinkRow : IRow, IStamped
{
    public Guid Id { get; set; }

    public Guid EntryId { get; set; }

    public string Url { get; set; } = "";

    public string? Title { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// A deadline reminder. One row per deadline and date, so a date that is edited makes a new row. It is shown as a pop-up once
/// (<see cref="ShownAt"/>) and stays in the list afterwards. Written by the evaluator, so it is not part of undo.
/// </summary>
public sealed class NotificationRow : IRow
{
    public Guid Id { get; set; }

    public string Kind { get; set; } = "";

    /// <summary>competition, brew or keg_loan.</summary>
    public string SourceType { get; set; } = "";

    public Guid SourceId { get; set; }

    public DateOnly DueDate { get; set; }

    public string Title { get; set; } = "";

    public string? Detail { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ShownAt { get; set; }
}

public static class EntryStatus
{
    public const string Planned = "planned";
    public const string Entered = "entered";
    public const string Judged = "judged";

    public static bool IsValid(string? status) => status is Planned or Entered or Judged;
}

public static class Medals
{
    public const string Gold = "gold";
    public const string Silver = "silver";
    public const string Bronze = "bronze";

    public static bool IsValid(string? medal) => medal is Gold or Silver or Bronze;
}

public static class NotificationKinds
{
    public const string BrewBy = "brew_by";
    public const string ConditionBy = "condition_by";
    public const string PackageBy = "package_by";
    public const string EntryDeadline = "entry_deadline";
    public const string ShippingDeadline = "shipping_deadline";
    public const string KegLoanReturn = "keg_loan_return";

    public static readonly string[] All = [BrewBy, ConditionBy, PackageBy, EntryDeadline, ShippingDeadline, KegLoanReturn];
}

public static class NotificationSources
{
    public const string Competition = "competition";
    public const string Brew = "brew";
    public const string KegLoan = "keg_loan";
}
