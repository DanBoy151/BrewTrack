namespace BrewTrack.Api.Brews;

/// <summary>A place a brew ferments (Data Model, section 4.1). Retired, never deleted, so history survives.</summary>
public sealed class FermenterRow
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public required string Type { get; set; }

    public decimal CapacityL { get; set; }

    public bool PressureCapable { get; set; }

    public bool TempControlled { get; set; }

    public int SortOrder { get; set; }

    public string? Notes { get; set; }

    public DateTimeOffset? RetiredAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Postgres xmin, the optimistic concurrency token. Sent to clients as the opaque <c>version</c>.</summary>
    public uint Version { get; set; }
}

/// <summary>The shared beer/batch entity (Data Model, section 4.2). A slot is all of fermenter, start week and duration, or none.</summary>
public sealed class BrewRow
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public string? Style { get; set; }

    public required string Colour { get; set; }

    public Guid? FermenterId { get; set; }

    public DateOnly? StartWeek { get; set; }

    public int? DurationWeeks { get; set; }

    public decimal? VolumeL { get; set; }

    public string? Notes { get; set; }

    public string Source { get; set; } = BrewSources.Planned;

    /// <summary>Brewfather ids arrive in stage 3. They are plain text with no foreign key (Data Model, section 7.2).</summary>
    public string? BfBatchId { get; set; }

    public string? BfRecipeId { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public uint Version { get; set; }

    public Slot? Slot => FermenterId is { } f && StartWeek is { } s && DurationWeeks is { } d ? new Slot(f, s, d) : null;
}

public static class BrewSources
{
    public const string Planned = "planned";
    public const string FromBatch = "from_batch";
}
