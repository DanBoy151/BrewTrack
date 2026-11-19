using BrewTrack.Api.Platform.Rows;

namespace BrewTrack.Api.Taps;

/// <summary>The shape of the two editable lists, tap locations and tap types (Data Model, section 6.1).</summary>
public abstract class LookupRow : IRetirable, IStamped
{
    public Guid Id { get; set; }

    public string Name { get; set; } = "";

    public int SortOrder { get; set; }

    public DateTimeOffset? RetiredAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public uint Version { get; set; }
}

public sealed class TapLocationRow : LookupRow;

public sealed class TapTypeRow : LookupRow;

public sealed class TapRow : IRetirable, IStamped
{
    public Guid Id { get; set; }

    public string Name { get; set; } = "";

    public Guid LocationId { get; set; }

    public Guid TypeId { get; set; }

    public int SortOrder { get; set; }

    public string? Notes { get; set; }

    public DateTimeOffset? RetiredAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public uint Version { get; set; }
}

/// <summary>What is on a tap now (<c>ToAt</c> is null) and what has been (Data Model, section 6.3).</summary>
public sealed class TapAssignmentRow : IRow
{
    public Guid Id { get; set; }

    public Guid TapId { get; set; }

    public Guid KegFillId { get; set; }

    public DateTimeOffset FromAt { get; set; }

    public DateTimeOffset? ToAt { get; set; }
}

/// <summary>The ordered "what is next" plan for a tap (Data Model, section 6.4). Hard-deleted when fulfilled or removed.</summary>
public sealed class TapQueueItemRow : IRow
{
    public Guid Id { get; set; }

    public Guid TapId { get; set; }

    public Guid BrewId { get; set; }

    public Guid? KegFillId { get; set; }

    public DateOnly? IndicativeDate { get; set; }

    public int SortOrder { get; set; }

    public string? Notes { get; set; }

    public uint Version { get; set; }
}

public static class LookupKinds
{
    public const string Location = "location";
    public const string Type = "type";

    public static bool IsValid(string? kind) => kind is Location or Type;
}
