namespace BrewTrack.Api.Persistence;

/// <summary>Key/value configuration (Data Model, section 3.1). Value is a JSON document.</summary>
public sealed class SettingRow
{
    public required string Key { get; set; }

    /// <summary>jsonb, stored as text here and parsed at the edges.</summary>
    public required string Value { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Postgres xmin, used as the optimistic concurrency token.</summary>
    public uint Version { get; set; }
}

/// <summary>Append-only audit log (Data Model, section 3.2).</summary>
public sealed class AuditLogRow
{
    public long Id { get; set; }

    public DateTimeOffset At { get; set; }

    public Guid CommandId { get; set; }

    public Guid? UndoOf { get; set; }

    public required string Command { get; set; }

    public required string EntityType { get; set; }

    public Guid EntityId { get; set; }

    public required string Action { get; set; }

    /// <summary>Full row before the change, as JSON. Null on create.</summary>
    public string? Before { get; set; }

    /// <summary>Full row after the change, as JSON. Null on delete.</summary>
    public string? After { get; set; }
}
