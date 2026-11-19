using BrewTrack.Api.Platform.Rows;

namespace BrewTrack.Api.Kegs;

/// <summary>A keg (Data Model, section 5.1). Retired, never deleted, so fill history survives.</summary>
public sealed class KegRow : IRetirable, IStamped
{
    public Guid Id { get; set; }

    public string Name { get; set; } = "";

    public decimal VolumeL { get; set; }

    public string Type { get; set; } = "";

    public string? Notes { get; set; }

    public int SortOrder { get; set; }

    public DateTimeOffset? RetiredAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Postgres xmin, the optimistic concurrency token. Sent to clients as the opaque <c>version</c>.</summary>
    public uint Version { get; set; }
}

/// <summary>A record of beer put into a keg (Data Model, section 5.2). The state of a keg is a view over these rows.</summary>
public sealed class KegFillRow : IRow, IStamped
{
    public Guid Id { get; set; }

    public Guid KegId { get; set; }

    public Guid? BrewId { get; set; }

    public string? Label { get; set; }

    public decimal VolumeL { get; set; }

    public DateOnly FilledWeek { get; set; }

    public DateOnly? ExpectedEmptyWeek { get; set; }

    /// <summary>Written only by the KegKing adapter in phase 2. Read-only in stage 2.</summary>
    public DateTimeOffset? EstimatedEmptyAt { get; set; }

    public DateOnly? EmptiedWeek { get; set; }

    public string Status { get; set; } = FillStatus.Planned;

    public string? Notes { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public uint Version { get; set; }
}

public sealed class KegLoanRow : IRow, IStamped
{
    public Guid Id { get; set; }

    public Guid KegId { get; set; }

    public string Borrower { get; set; } = "";

    public DateOnly DateOut { get; set; }

    public DateOnly ExpectedReturn { get; set; }

    public DateOnly? ReturnedOn { get; set; }

    public string? Notes { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public uint Version { get; set; }
}

public static class FillStatus
{
    public const string Planned = "planned";
    public const string Filled = "filled";
    public const string Emptied = "emptied";

    public static bool IsValid(string? status) => status is Planned or Filled or Emptied;
}
