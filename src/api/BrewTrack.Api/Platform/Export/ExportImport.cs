using System.Data;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace BrewTrack.Api.Platform.Export;

public static class AppInfo
{
    public static string Version { get; } =
        (typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0")
        .Split('+')[0];
}

public static class ExportFormat
{
    /// <summary>Raised whenever a table or column changes incompatibly. An upgrader is added for each step.</summary>
    public const int CurrentVersion = 3;
}

public sealed class BackupOptions
{
    public string Directory { get; set; } = "backups";
}

/// <summary>Upgrades an export document by one format version, so old exports can still be restored.</summary>
public interface IImportUpgrader
{
    int FromVersion { get; }

    void Upgrade(JsonObject document);
}

/// <summary>
/// Version 1 to 2 (stage 4): competitions, entries, scoresheet links and notifications arrive. An older file has none of them,
/// so each becomes an empty table, and the file then reads exactly like a current one.
/// </summary>
public sealed class V1ToV2Upgrader : IImportUpgrader
{
    public static readonly string[] NewTables = ["competition", "competition_entry", "scoresheet_link", "notification"];

    public int FromVersion => 1;

    public void Upgrade(JsonObject document)
    {
        var data = document["data"] as JsonObject ?? new JsonObject();
        document["data"] = data;
        foreach (var table in NewTables) data[table] ??= new JsonArray();
    }
}

/// <summary>
/// Version 2 to 3 (stage 5): the ingredient groups and the names assigned to them arrive. An older file has neither, so each becomes an
/// empty table. The usage rows are derived from the Brewfather snapshots and are not exported.
/// </summary>
public sealed class V2ToV3Upgrader : IImportUpgrader
{
    public static readonly string[] NewTables = ["ingredient_group", "ingredient_alias"];

    public int FromVersion => 2;

    public void Upgrade(JsonObject document)
    {
        var data = document["data"] as JsonObject ?? new JsonObject();
        document["data"] = data;
        foreach (var table in NewTables) data[table] ??= new JsonArray();
    }
}

public static class ImportUpgrades
{
    /// <summary>Applies upgraders until the document is at the target version. Returns the original version when upgraded.</summary>
    public static int? Apply(JsonObject document, IEnumerable<IImportUpgrader> upgraders, int targetVersion)
    {
        var start = document["format_version"]!.GetValue<int>();
        var version = start;
        var byFrom = upgraders.ToDictionary(u => u.FromVersion);
        while (version < targetVersion)
        {
            if (!byFrom.TryGetValue(version, out var upgrader))
            {
                throw new AppException("IMPORT_INVALID", 400, "Cannot import this file",
                    $"There is no way to upgrade format version {version}.");
            }
            upgrader.Upgrade(document);
            version++;
            document["format_version"] = version;
        }
        return version == start ? null : start;
    }
}

/// <summary>Builds the versioned JSON export (Data Model, section 9.1).</summary>
public sealed class ExportService(BrewTrackDb db, IEnumerable<IExportTable> tables, IClock clock)
{
    public async Task<JsonObject> BuildAsync(CancellationToken cancellationToken)
    {
        // One snapshot, so the export is consistent while edits continue.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var settings = new JsonObject();
        var rows = await db.Settings.AsNoTracking().OrderBy(x => x.Key).ToListAsync(cancellationToken);
        foreach (var row in rows) settings[row.Key] = JsonNode.Parse(row.Value);

        var data = new JsonObject();
        foreach (var table in tables) data[table.Name] = await table.ExportAsync(db, cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return new JsonObject
        {
            ["format_version"] = ExportFormat.CurrentVersion,
            ["app_version"] = AppInfo.Version,
            ["exported_at"] = clock.UtcNow.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            ["settings"] = settings,
            ["data"] = data,
        };
    }

    public static string ToJson(JsonObject document) =>
        document.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
}

public sealed record ImportPreview(
    string PreviewToken, int FormatVersion, int? UpgradedFrom,
    IReadOnlyDictionary<string, int> WillReplace, IReadOnlyDictionary<string, int> Current, DateTimeOffset ExpiresAt);

public sealed record ImportRequest(string PreviewToken, bool ConfirmReplace);

public sealed record ImportResult(string BackupFile, IReadOnlyDictionary<string, int> Replaced);

/// <summary>Full-replace restore in two steps, so the server and not only the UI enforces the confirmation (V19).</summary>
public sealed class ImportService(
    BrewTrackDb db,
    IEnumerable<IExportTable> tables,
    IEnumerable<IImportUpgrader> upgraders,
    SettingsCatalog catalog,
    SettingsService settings,
    ExportService exporter,
    IMemoryCache cache,
    IClock clock,
    IOptions<BackupOptions> backupOptions,
    ILogger<ImportService> logger)
{
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(15);

    private sealed record Pending(JsonObject Document, IReadOnlyDictionary<string, int> Counts);

    public async Task<ImportPreview> PreviewAsync(JsonElement body, CancellationToken cancellationToken)
    {
        if (JsonNode.Parse(body.GetRawText()) is not JsonObject document)
            throw Invalid("The file is not an export document.");

        if (document["format_version"] is not JsonValue fv || !fv.TryGetValue<int>(out var version))
            throw Invalid("format_version is missing or not a whole number.");
        if (version > ExportFormat.CurrentVersion)
        {
            throw new AppException("IMPORT_FORMAT_UNSUPPORTED", 400, "Export is from a newer version",
                $"This file is format version {version}. This app understands up to {ExportFormat.CurrentVersion}.");
        }
        if (version < 1) throw Invalid("format_version must be 1 or more.");

        var upgradedFrom = ImportUpgrades.Apply(document, upgraders, ExportFormat.CurrentVersion);
        var counts = Validate(document);

        var current = new Dictionary<string, int> { ["settings"] = await db.Settings.CountAsync(cancellationToken) };
        foreach (var table in tables) current[table.Name] = await table.CountAsync(db, cancellationToken);

        var token = WebEncoders(RandomNumberGenerator.GetBytes(32));
        var expires = clock.UtcNow.Add(TokenLifetime);
        cache.Set(token, new Pending(document, counts), TokenLifetime);

        return new ImportPreview(token, ExportFormat.CurrentVersion, upgradedFrom, counts, current, expires);
    }

    public async Task<ImportResult> ImportAsync(ImportRequest request, CancellationToken cancellationToken)
    {
        if (!request.ConfirmReplace)
        {
            throw AppException.Conflict("IMPORT_NOT_CONFIRMED", "Import not confirmed",
                "Set confirmReplace to true to replace all current data.");
        }
        if (!cache.TryGetValue(request.PreviewToken, out Pending? pending) || pending is null)
        {
            throw AppException.Conflict("IMPORT_TOKEN_EXPIRED", "Preview expired",
                "Preview the file again before importing.");
        }

        // The way back if the restore turns out to be wrong.
        var backup = await exporter.BuildAsync(cancellationToken);
        var directory = Path.GetFullPath(backupOptions.Value.Directory);
        Directory.CreateDirectory(directory);
        var fileName = $"brewtrack-pre-import-{clock.UtcNow:yyyyMMdd'T'HHmmss'Z'}.json";
        await File.WriteAllTextAsync(Path.Combine(directory, fileName), ExportService.ToJson(backup), cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        await db.Settings.ExecuteDeleteAsync(cancellationToken);
        foreach (var table in tables.Reverse()) await table.ClearAsync(db, cancellationToken);
        db.ChangeTracker.Clear();

        var now = clock.UtcNow;
        foreach (var (key, value) in pending.Document["settings"]!.AsObject())
        {
            db.Settings.Add(new SettingRow { Key = key, Value = value!.ToJsonString(), UpdatedAt = now });
        }
        await db.SaveChangesAsync(cancellationToken);

        var data = pending.Document["data"] as JsonObject ?? new JsonObject();
        try
        {
            foreach (var table in tables)
            {
                if (data[table.Name] is JsonArray rows && rows.Count > 0) await table.InsertAsync(db, rows, cancellationToken);
            }
        }
        catch (DbUpdateException ex)
        {
            // For example a brew that points at a fermenter that is not in the file. The transaction rolls back, so nothing changed.
            logger.LogWarning(ex, "Import rejected by a database rule");
            db.ChangeTracker.Clear();
            throw new AppException("IMPORT_INVALID", 400, "Cannot import this file",
                "The data breaks a database rule (for example a reference to a row that is not in the file). Nothing was changed.");
        }

        await transaction.CommitAsync(cancellationToken);
        db.ChangeTracker.Clear();

        // An older export may lack newer settings.
        await settings.EnsureDefaultsAsync(cancellationToken);
        cache.Remove(request.PreviewToken);
        logger.LogInformation("Import complete. Previous data saved to {BackupFile}", fileName);
        return new ImportResult(fileName, pending.Counts);
    }

    private IReadOnlyDictionary<string, int> Validate(JsonObject document)
    {
        var errors = new Dictionary<string, List<string>>();
        void Add(string field, string message)
        {
            if (!errors.TryGetValue(field, out var list)) errors[field] = list = [];
            list.Add(message);
        }

        var counts = new Dictionary<string, int>();

        if (document["settings"] is not JsonObject settingsObject) Add("settings", "settings must be an object.");
        else
        {
            foreach (var (key, value) in settingsObject)
            {
                var element = value is null ? default : JsonSerializer.SerializeToElement(value);
                var message = value is null ? "Value is required." : catalog.Validate(key, element);
                if (message is not null) Add($"settings.{key}", message);
            }
            counts["settings"] = settingsObject.Count;
        }

        if (document["data"] is not JsonObject data) Add("data", "data must be an object.");
        else
        {
            var known = tables.ToDictionary(t => t.Name);
            foreach (var name in data.Select(p => p.Key).Where(n => !known.ContainsKey(n)))
                Add($"data.{name}", "Unknown table.");
            foreach (var table in tables)
            {
                if (data[table.Name] is not JsonArray rows)
                {
                    if (data.ContainsKey(table.Name)) Add($"data.{table.Name}", "Must be an array.");
                    counts[table.Name] = 0;
                    continue;
                }
                foreach (var problem in table.Validate(rows)) Add($"data.{table.Name}", problem);
                counts[table.Name] = rows.Count;
            }
        }

        if (errors.Count > 0)
        {
            throw new AppException("IMPORT_INVALID", 400, "Cannot import this file",
                "The file has problems. Nothing was changed.",
                errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));
        }
        return counts;
    }

    private static AppException Invalid(string detail) =>
        new("IMPORT_INVALID", 400, "Cannot import this file", detail);

    private static string WebEncoders(byte[] bytes) =>
        Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
}
