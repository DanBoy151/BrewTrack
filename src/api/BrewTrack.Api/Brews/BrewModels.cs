using System.Globalization;
using System.Text.Json.Nodes;
using BrewTrack.Api.Common;

namespace BrewTrack.Api.Brews;

// ---- What the API returns -------------------------------------------------------------------------------------

public sealed record FermenterDto(
    Guid Id, string Name, string Type, decimal CapacityL, bool PressureCapable, bool TempControlled,
    int SortOrder, string? Notes, DateTimeOffset? RetiredAt, string Version)
{
    public static FermenterDto From(FermenterRow r) => new(
        r.Id, r.Name, r.Type, r.CapacityL, r.PressureCapable, r.TempControlled, r.SortOrder, r.Notes, r.RetiredAt,
        r.Version.ToString(CultureInfo.InvariantCulture));
}

/// <param name="BfBatchStatus">The status of the linked Brewfather batch (such as Fermenting), read from the saved copy. Only the calendar fills it in.</param>
public sealed record BrewDto(
    Guid Id, string Name, string? Style, string Colour, Guid? FermenterId, DateOnly? StartWeek, int? DurationWeeks,
    DateOnly? EndWeek, decimal? VolumeL, string? Notes, string Source, string? BfBatchId, string? BfRecipeId,
    bool IsDone, DateTimeOffset? DeletedAt, string Version, string? BfBatchStatus = null)
{
    /// <param name="currentMonday">The Monday of the current week in the configured time zone, so "done" needs no clock here.</param>
    public static BrewDto From(BrewRow r, DateOnly currentMonday)
    {
        var end = r.Slot?.EndWeek;
        return new BrewDto(
            r.Id, r.Name, r.Style, r.Colour, r.FermenterId, r.StartWeek, r.DurationWeeks, end, r.VolumeL, r.Notes,
            r.Source, r.BfBatchId, r.BfRecipeId, end is { } e && e <= currentMonday, r.DeletedAt,
            r.Version.ToString(CultureInfo.InvariantCulture));
    }
}

public sealed record CalendarWeek(DateOnly WeekStart, int IsoYear, int IsoWeek, string Month, bool IsCurrent);

public sealed record CalendarOverlap(Guid FermenterId, IReadOnlyList<Guid> BrewIds, DateOnly FromWeek, DateOnly ToWeek);

public sealed record CalendarLayers(IReadOnlyList<object> Deadlines);

/// <summary>Supplies the deadline markers for the weeks in view. The competitions module implements it, so the brews module does not depend on it.</summary>
public interface IDeadlineLayerSource
{
    /// <param name="toExclusive">The first day after the last week shown.</param>
    Task<IReadOnlyList<object>> DeadlinesAsync(DateOnly from, DateOnly toExclusive, CancellationToken cancellationToken);
}

public sealed record CalendarResponse(
    DateOnly From, DateOnly To, IReadOnlyList<CalendarWeek> Weeks, IReadOnlyList<FermenterDto> Fermenters,
    IReadOnlyList<BrewDto> Brews, IReadOnlyList<CalendarOverlap> Overlaps, IReadOnlyList<BrewDto> Unscheduled,
    int UnscheduledCount, CalendarLayers Layers);

// ---- What clients send ----------------------------------------------------------------------------------------

public sealed record FermenterRequest(
    string Name, string Type, decimal CapacityL, bool PressureCapable, bool TempControlled, string? Notes);

public sealed record FermenterUpdateRequest(
    string Name, string Type, decimal CapacityL, bool PressureCapable, bool TempControlled, string? Notes, string Version);

public sealed record VersionRequest(string Version);

public sealed record ReorderRequest(IReadOnlyList<Guid> Ids);

public sealed record BrewCreateRequest(
    string Name, string? Style, string? Colour, decimal? VolumeL, string? Notes,
    Guid? FermenterId, DateOnly? StartWeek, int? DurationWeeks, string? BfBatchId = null, string? BfRecipeId = null);

public sealed record BrewUpdateRequest(
    string Name, string? Style, string Colour, decimal? VolumeL, string? Notes,
    Guid? FermenterId, DateOnly? StartWeek, int? DurationWeeks, string Version, string? BfBatchId = null, string? BfRecipeId = null);

public sealed record BrewMoveRequest(Guid FermenterId, DateOnly StartWeek, string Version);

public sealed record BrewResizeRequest(DateOnly StartWeek, int DurationWeeks, string Version);

// ---- Audit snapshots ------------------------------------------------------------------------------------------

/// <summary>
/// The JSON form of a row, used for audit snapshots, undo and the export. Property names are the column names.
/// Snapshots are compared to decide whether a row has changed since a command, so the same row always produces the
/// same JSON: ids are strings (as they are once read back from the audit log), timestamps are cut to the microseconds
/// Postgres keeps and decimals go through double.
/// </summary>
public static class RowJson
{
    public static DateTimeOffset Micro(DateTimeOffset t) => new(t.Ticks - (t.Ticks % 10), t.Offset);

    public static string Stamp(DateTimeOffset t) =>
        t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);

    public static DateTimeOffset ParseStamp(string s) =>
        DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).ToUniversalTime();

    public static DateOnly ParseDate(string s) => DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static JsonObject Fermenter(FermenterRow r) => new()
    {
        ["id"] = r.Id.ToString(),
        ["name"] = r.Name,
        ["type"] = r.Type,
        ["capacity_l"] = (double)r.CapacityL,
        ["pressure_capable"] = r.PressureCapable,
        ["temp_controlled"] = r.TempControlled,
        ["sort_order"] = r.SortOrder,
        ["notes"] = r.Notes,
        ["retired_at"] = r.RetiredAt is { } t ? Stamp(t) : null,
        ["created_at"] = Stamp(r.CreatedAt),
        ["updated_at"] = Stamp(r.UpdatedAt),
    };

    public static void ApplyFermenter(JsonNode n, FermenterRow r, bool includeIdentity)
    {
        if (includeIdentity)
        {
            r.Id = Guid.Parse(n["id"]!.GetValue<string>());
            r.CreatedAt = ParseStamp(n["created_at"]!.GetValue<string>());
        }
        r.Name = n["name"]!.GetValue<string>();
        r.Type = n["type"]!.GetValue<string>();
        r.CapacityL = Round(n["capacity_l"]!.GetValue<double>());
        r.PressureCapable = n["pressure_capable"]!.GetValue<bool>();
        r.TempControlled = n["temp_controlled"]!.GetValue<bool>();
        r.SortOrder = n["sort_order"]!.GetValue<int>();
        r.Notes = n["notes"]?.GetValue<string>();
        r.RetiredAt = n["retired_at"] is { } rt ? ParseStamp(rt.GetValue<string>()) : null;
        r.UpdatedAt = ParseStamp(n["updated_at"]!.GetValue<string>());
    }

    public static JsonObject Brew(BrewRow r) => new()
    {
        ["id"] = r.Id.ToString(),
        ["name"] = r.Name,
        ["style"] = r.Style,
        ["colour"] = r.Colour,
        ["fermenter_id"] = r.FermenterId?.ToString(),
        ["start_week"] = r.StartWeek is { } s ? Day(s) : null,
        ["duration_weeks"] = r.DurationWeeks,
        ["volume_l"] = r.VolumeL is { } v ? (double)v : null,
        ["notes"] = r.Notes,
        ["source"] = r.Source,
        ["bf_batch_id"] = r.BfBatchId,
        ["bf_recipe_id"] = r.BfRecipeId,
        ["deleted_at"] = r.DeletedAt is { } d ? Stamp(d) : null,
        ["created_at"] = Stamp(r.CreatedAt),
        ["updated_at"] = Stamp(r.UpdatedAt),
    };

    public static void ApplyBrew(JsonNode n, BrewRow r, bool includeIdentity)
    {
        if (includeIdentity)
        {
            r.Id = Guid.Parse(n["id"]!.GetValue<string>());
            r.CreatedAt = ParseStamp(n["created_at"]!.GetValue<string>());
        }
        r.Name = n["name"]!.GetValue<string>();
        r.Style = n["style"]?.GetValue<string>();
        r.Colour = n["colour"]!.GetValue<string>();
        r.FermenterId = n["fermenter_id"] is { } f ? Guid.Parse(f.GetValue<string>()) : null;
        r.StartWeek = n["start_week"] is { } s ? ParseDate(s.GetValue<string>()) : null;
        r.DurationWeeks = n["duration_weeks"]?.GetValue<int>();
        r.VolumeL = n["volume_l"] is { } v ? Round(v.GetValue<double>()) : null;
        r.Notes = n["notes"]?.GetValue<string>();
        r.Source = n["source"]!.GetValue<string>();
        r.BfBatchId = n["bf_batch_id"]?.GetValue<string>();
        r.BfRecipeId = n["bf_recipe_id"]?.GetValue<string>();
        r.DeletedAt = n["deleted_at"] is { } d ? ParseStamp(d.GetValue<string>()) : null;
        r.UpdatedAt = ParseStamp(n["updated_at"]!.GetValue<string>());
    }

    /// <summary>
    /// Whether a row is still as a command left it. <c>updated_at</c> is ignored: it is bookkeeping, and an undo of a
    /// later command rewrites it, which must not stop an earlier command being undone next.
    /// </summary>
    public static bool SameContent(JsonNode current, JsonNode recorded)
    {
        var a = current.DeepClone().AsObject();
        var b = recorded.DeepClone().AsObject();
        a.Remove("updated_at");
        b.Remove("updated_at");
        return JsonNode.DeepEquals(a, b);
    }

    public static decimal Round(double value) => Math.Round((decimal)value, 2, MidpointRounding.AwayFromZero);

    /// <summary>The audit action for a change that flips a retired or deleted marker, otherwise an update.</summary>
    public static string ActionFor(JsonNode before, JsonNode after, string marker, string markedAction, string unmarkedAction)
    {
        var was = before[marker] is not null;
        var now = after[marker] is not null;
        if (!was && now) return markedAction;
        if (was && !now) return unmarkedAction;
        return "update";
    }
}

/// <summary>Weeks and "today" in the configured time zone (setting <c>time.zone</c>).</summary>
public static class LocalWeek
{
    public static DateOnly CurrentMonday(DateTimeOffset now, string? zoneId) => IsoWeek.MondayOf(Today(now, zoneId));

    public static DateOnly Today(DateTimeOffset now, string? zoneId)
    {
        TimeZoneInfo zone;
        try { zone = zoneId is null ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(zoneId); }
        catch (TimeZoneNotFoundException) { zone = TimeZoneInfo.Utc; }
        catch (InvalidTimeZoneException) { zone = TimeZoneInfo.Utc; }
        var local = TimeZoneInfo.ConvertTime(now, zone);
        return DateOnly.FromDateTime(local.DateTime);
    }
}
