using System.Globalization;
using System.Text.Json;
using BrewTrack.Api.Common;
using BrewTrack.Api.Integrations;
using BrewTrack.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Ingredients;

/// <summary>
/// Keeps the usage rows in step with the raw Brewfather snapshots. The rows are derived, so any of this can be redone: a change
/// to the rules (see <see cref="IngredientRules"/>) is picked up by re-deriving from the snapshots, with no call to Brewfather.
/// </summary>
public static class IngredientDerivation
{
    /// <summary>Replaces one batch's lines. The caller saves, so a sync stays one transaction.</summary>
    public static void Replace(BrewTrackDb db, string batchId, JsonElement raw, IEnumerable<IngredientUsageRow> existing, DateTimeOffset now)
    {
        db.IngredientUsage.RemoveRange(existing);
        db.IngredientUsage.AddRange(Rows(batchId, raw, now));
    }

    public static IEnumerable<IngredientUsageRow> Rows(string batchId, JsonElement raw, DateTimeOffset now) =>
        IngredientRules.Derive(raw, batchId).Select(l => new IngredientUsageRow
        {
            Id = Guid.CreateVersion7(), BatchId = batchId, LineNo = l.LineNo, Category = l.Category, Name = l.Name, Key = l.Key,
            Amount = l.Amount, Unit = l.Unit, SourceAmount = l.SourceAmount, SourceUnit = l.SourceUnit, InventoryId = l.InventoryId, Local = l.Local, DerivedAt = now,
        });

    /// <summary>Rebuilds every batch's lines from its stored snapshot.</summary>
    public static async Task<RederiveResult> RebuildAsync(BrewTrackDb db, DateTimeOffset now, CancellationToken ct)
    {
        db.IngredientUsage.RemoveRange(await db.IngredientUsage.ToListAsync(ct));
        var snapshots = await db.BfRawSnapshots.AsNoTracking().Where(x => x.EntityType == OverrideTargets.Batch).ToListAsync(ct);
        var lines = 0;
        foreach (var snapshot in snapshots)
        {
            using var doc = JsonDocument.Parse(snapshot.Raw);
            var rows = Rows(snapshot.EntityId, doc.RootElement, now).ToList();
            db.IngredientUsage.AddRange(rows);
            lines += rows.Count;
        }
        await db.SaveChangesAsync(ct);
        return new RederiveResult(snapshots.Count, lines);
    }
}

/// <summary>Reads the ingredient dashboard (API Outline, section 11c): reports, the needs-grouping list, the lines behind a number, groups and chart data.</summary>
public sealed class IngredientReader(BrewTrackDb db, IClock clock)
{
    private sealed record Loaded(IReadOnlyList<BatchFact> Batches, IReadOnlyList<UsageLine> Lines, Func<string, string, GroupRef?> GroupOf);

    public async Task<ReportDto> ReportAsync(int? year, CancellationToken ct)
    {
        var data = await LoadAsync(ct);
        var counted = IngredientRules.Counted(data.Batches, year);
        var report = IngredientRules.Report(counted, data.Lines, data.GroupOf);
        return new ReportDto(year, IngredientRules.Years(data.Batches), counted.Count,
            report.ToDictionary(c => c.Key, c => (IReadOnlyList<ReportRowDto>)c.Value.Select(r => new ReportRowDto(r.Ref, r.Name, r.Assigned, r.Batches, r.Totals, r.Variants)).ToList()));
    }

    /// <summary>Names across every counted batch that no group has been assigned to, so the list shrinks as the user works through it.</summary>
    public async Task<IReadOnlyList<NeedsGroupingDto>> NeedsGroupingAsync(CancellationToken ct)
    {
        var data = await LoadAsync(ct);
        var counted = IngredientRules.Counted(data.Batches, null);
        var report = IngredientRules.Report(counted, data.Lines, data.GroupOf);
        var result = new List<NeedsGroupingDto>();
        foreach (var category in IngredientCategories.All)
        {
            foreach (var row in report[category].Where(r => !r.Assigned))
                result.Add(new NeedsGroupingDto(category, row.Ref[2..], row.Name, row.Batches, row.Totals, row.Variants));
        }
        return result;
    }

    /// <summary>The batch lines behind one row of the report (a group, or an unassigned name).</summary>
    public async Task<IReadOnlyList<UsageLineDto>> LinesAsync(string category, string reference, int? year, CancellationToken ct)
    {
        if (!IngredientCategories.All.Contains(category)) throw AppException.Validation(new Dictionary<string, string[]> { ["category"] = ["Unknown category."] });
        var data = await LoadAsync(ct);
        var counted = IngredientRules.Counted(data.Batches, year).ToDictionary(b => b.Id);

        bool Matches(string key)
        {
            var group = data.GroupOf(category, key);
            return group is not null ? IngredientRules.GroupRef(group.Id) == reference : IngredientRules.KeyRef(key) == reference;
        }

        if (category == IngredientCategories.Style)
        {
            return counted.Values.Where(b => Matches(IngredientRules.NormaliseName(StyleOf(b))))
                .OrderByDescending(b => b.BrewDate).ThenByDescending(b => b.BatchNo)
                .Select(b => new UsageLineDto(b.Id, b.BatchNo, b.Name, b.BrewDate, StyleOf(b), 1, "batch", 1, "batch", null, false)).ToList();
        }
        return data.Lines.Where(l => l.Category == category && counted.ContainsKey(l.BatchId) && Matches(l.Key))
            .Select(l => (Line: l, Batch: counted[l.BatchId]))
            .OrderByDescending(x => x.Batch.BrewDate).ThenByDescending(x => x.Batch.BatchNo).ThenBy(x => x.Line.LineNo)
            .Select(x => new UsageLineDto(x.Batch.Id, x.Batch.BatchNo, x.Batch.Name, x.Batch.BrewDate, x.Line.Name, x.Line.Amount, x.Line.Unit,
                x.Line.SourceAmount, x.Line.SourceUnit, x.Line.InventoryId, x.Line.Local)).ToList();
    }

    public async Task<ChartsDto> ChartsAsync(int? year, CancellationToken ct)
    {
        var report = await ReportAsync(year, ct);
        return new ChartsDto(year,
            report.Categories[IngredientCategories.Style].Select(r => new ChartSlice(r.Name, r.Batches)).OrderByDescending(s => s.Value).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            report.Categories[IngredientCategories.Hop].Select(r => new ChartSlice(r.Name, r.Totals.Where(t => t.Unit == "g").Sum(t => t.Amount)))
                .Where(s => s.Value > 0).OrderByDescending(s => s.Value).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList());
    }

    public async Task<IReadOnlyList<GroupDto>> GroupsAsync(string? category, CancellationToken ct)
    {
        var groups = await db.IngredientGroups.AsNoTracking().Where(x => category == null || x.Category == category).OrderBy(x => x.Category).ThenBy(x => x.Name).ToListAsync(ct);
        var aliases = (await db.IngredientAliases.AsNoTracking().ToListAsync(ct)).ToLookup(a => a.GroupId);
        return groups.Select(g => GroupDto.From(g, aliases[g.Id].OrderBy(a => a.Key, StringComparer.Ordinal)
            .Select(a => new AliasDto(a.Id, a.Key, a.Version.ToString(CultureInfo.InvariantCulture))).ToList())).ToList();
    }

    public async Task<RederiveResult> RederiveAsync(CancellationToken ct) => await IngredientDerivation.RebuildAsync(db, clock.UtcNow, ct);

    private static string StyleOf(BatchFact b) => string.IsNullOrWhiteSpace(b.StyleName) ? IngredientRules.NoStyle : b.StyleName.Trim();

    private async Task<Loaded> LoadAsync(CancellationToken ct)
    {
        // The first read after an upgrade has nothing derived yet, so derive from the snapshots already held.
        if (!await db.IngredientUsage.AnyAsync(ct) && await db.BfRawSnapshots.AnyAsync(x => x.EntityType == OverrideTargets.Batch, ct))
            await IngredientDerivation.RebuildAsync(db, clock.UtcNow, ct);

        var rows = await db.BfBatches.AsNoTracking().ToListAsync(ct);
        var overrides = await db.Overrides.AsNoTracking().Where(o => o.EntityType == OverrideTargets.Batch).ToListAsync(ct);
        var facts = rows.Select(r =>
        {
            string? Effective(string field) => OverlayRules.Effective(OverlayRules.BatchValue(r, field), overrides.FirstOrDefault(o => o.EntityId == r.Id && o.Field == field));
            var date = Effective("brewDate");
            return new BatchFact(r.Id, r.BatchNo, Effective("name") ?? r.Name, r.Status,
                date is null ? null : DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture), Effective("styleName"));
        }).ToList();

        var lines = (await db.IngredientUsage.AsNoTracking().ToListAsync(ct))
            .Select(u => new UsageLine(u.BatchId, u.LineNo, u.Category, u.Name, u.Key, u.Amount, u.Unit, u.SourceAmount, u.SourceUnit, u.InventoryId, u.Local)).ToList();

        var groups = await db.IngredientGroups.AsNoTracking().ToDictionaryAsync(g => g.Id, ct);
        var aliases = (await db.IngredientAliases.AsNoTracking().ToListAsync(ct)).ToDictionary(a => (a.Category, a.Key));
        GroupRef? GroupOf(string category, string key) =>
            aliases.TryGetValue((category, key), out var a) && groups.TryGetValue(a.GroupId, out var g) ? new GroupRef(g.Id, g.Name) : null;
        return new Loaded(facts, lines, GroupOf);
    }
}
