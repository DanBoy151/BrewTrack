using System.Text.Json;
using System.Text.Json.Nodes;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Platform.Settings;

/// <summary>Change one or more settings in one command (API Outline, section 4).</summary>
public sealed record PatchSettingsCommand(IReadOnlyDictionary<string, JsonElement> Changes)
    : ICommand<Dictionary<string, JsonElement>>;

public sealed class PatchSettingsValidator(SettingsCatalog catalog) : IValidator<PatchSettingsCommand>
{
    public IReadOnlyDictionary<string, string[]> Validate(PatchSettingsCommand instance)
    {
        var errors = new Dictionary<string, string[]>();
        if (instance.Changes.Count == 0)
        {
            errors["changes"] = ["At least one setting is required."];
            return errors;
        }
        foreach (var (key, value) in instance.Changes)
        {
            var message = catalog.Validate(key, value);
            if (message is not null) errors[key] = [message];
        }
        return errors;
    }
}

public sealed class PatchSettingsHandler(BrewTrackDb db)
    : ICommandHandler<PatchSettingsCommand, Dictionary<string, JsonElement>>
{
    public async Task<Dictionary<string, JsonElement>> HandleAsync(
        PatchSettingsCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var keys = command.Changes.Keys.ToList();
        var rows = await db.Settings.Where(x => keys.Contains(x.Key)).ToDictionaryAsync(x => x.Key, cancellationToken);

        foreach (var (key, element) in command.Changes)
        {
            var newJson = JsonNode.Parse(element.GetRawText())!.ToJsonString();
            if (rows.TryGetValue(key, out var row))
            {
                if (JsonNode.DeepEquals(JsonNode.Parse(row.Value), JsonNode.Parse(newJson))) continue;
                var before = SettingsService.Snapshot(key, row.Value);
                row.Value = newJson;
                row.UpdatedAt = scope.At;
                scope.Record("setting", SettingsService.EntityId(key), AuditActions.Update, before,
                    SettingsService.Snapshot(key, newJson));
            }
            else
            {
                db.Settings.Add(new SettingRow { Key = key, Value = newJson, UpdatedAt = scope.At });
                scope.Record("setting", SettingsService.EntityId(key), AuditActions.Create, null,
                    SettingsService.Snapshot(key, newJson));
            }
        }

        // Tracked rows (including any just added) already carry the new values, so this is the state after the change.
        await db.Settings.LoadAsync(cancellationToken);
        return SettingsService.ToMap(db.Settings.Local);
    }
}
