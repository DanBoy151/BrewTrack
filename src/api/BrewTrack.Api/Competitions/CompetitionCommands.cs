using System.Text.Json.Nodes;
using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Integrations;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Rows;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Competitions;

// ---- Commands -------------------------------------------------------------------------------------------------

/// <summary>
/// <c>ConditionBy</c> and <c>BrewBy</c> are the dates the user typed. Null means "use the proposed date" (V21), so a form sends
/// null for a date it did not touch and the date back for one that is already manual.
/// </summary>
public sealed record CreateCompetitionCommand(
    string Name, string? Location, string? Website, decimal? EntryFee, string? FeeCurrency, int? MaxEntries, string? ShippingDetails,
    string? EligibleStyles, IReadOnlyList<CompetitionCategory>? Categories, DateOnly? EntryDeadline, DateOnly? JudgingDate, DateOnly? ShippingDeadline,
    DateOnly? ConditionBy, DateOnly? BrewBy, bool? CountsTowardBoty, string? Notes) : ICommand<CompetitionDto>;

public sealed record UpdateCompetitionCommand(
    Guid Id, string Name, string? Location, string? Website, decimal? EntryFee, string? FeeCurrency, int? MaxEntries,
    string? ShippingDetails, string? EligibleStyles, IReadOnlyList<CompetitionCategory>? Categories, DateOnly? EntryDeadline, DateOnly? JudgingDate, DateOnly? ShippingDeadline,
    DateOnly? ConditionBy, DateOnly? BrewBy, bool? CountsTowardBoty, string? Notes, string Version) : ICommand<CompetitionDto>;

public sealed record RetireCompetitionCommand(Guid Id, string Version) : ICommand<CompetitionDto>;

public sealed record RestoreCompetitionCommand(Guid Id, string Version) : ICommand<CompetitionDto>;

/// <summary>"Reset to proposed": hands the named dates (<c>conditionBy</c>, <c>brewBy</c>) back to the calculation.</summary>
public sealed record ResetDeadlinesCommand(Guid Id, IReadOnlyList<string> Fields, string Version) : ICommand<CompetitionDto>;

/// <summary>Enters a beer: either a brew, or a cached Brewfather batch that a brew is made from when there is none (V14).</summary>
public sealed record CreateEntryCommand(Guid CompetitionId, Guid? BrewId, string? BfBatchId, string? Category, string? Style, string? Status, string? Notes)
    : ICommand<EntryDto>;

public sealed record UpdateEntryCommand(Guid Id, Guid CompetitionId, string? Category, string? Style, string Status, string? Notes, string Version) : ICommand<EntryDto>;

/// <summary>Records the result and marks the entry judged. With nothing in it, the result is cleared and the entry goes back to entered.</summary>
public sealed record RecordResultCommand(Guid Id, string? Medal, int? Placing, decimal? Score, string? ResultNotes, string Version) : ICommand<EntryDto>;

public sealed record RetireEntryCommand(Guid Id, string Version) : ICommand<EntryDto>;

public sealed record RestoreEntryCommand(Guid Id, string Version) : ICommand<EntryDto>;

public sealed record AddScoresheetCommand(Guid EntryId, string Url, string? Title) : ICommand<ScoresheetDto>;

public sealed record RemoveScoresheetCommand(Guid Id) : ICommand<ScoresheetDto>;

// ---- Validation -----------------------------------------------------------------------------------------------

public static class CompetitionValidation
{
    public const int MaxName = 120;
    public const int MaxText = 2000;
    public const int MaxUrl = 2000;

    public static Dictionary<string, string[]> Competition(
        string? name, string? location, string? website, decimal? entryFee, string? feeCurrency, int? maxEntries, string? shippingDetails,
        string? eligibleStyles, IReadOnlyList<CompetitionCategory>? categories, string? notes)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(name)) errors["name"] = ["Name is required."];
        else if (name.Trim().Length > MaxName) errors["name"] = [$"Name must be {MaxName} characters or fewer."];
        if (location is { Length: > MaxName }) errors["location"] = [$"Location must be {MaxName} characters or fewer."];
        if (!string.IsNullOrWhiteSpace(website) && !IsWebAddress(website)) errors["website"] = ["Use a web address starting with http:// or https://."];
        if (entryFee is < 0 or > 100000) errors["entryFee"] = ["The fee must be between 0 and 100000."];
        if (!string.IsNullOrWhiteSpace(feeCurrency) && !IsCurrency(feeCurrency)) errors["feeCurrency"] = ["Use a three-letter currency code, such as AUD."];
        if (maxEntries is < 1 or > 1000) errors["maxEntries"] = ["Must be from 1 to 1000."];
        if (shippingDetails is { Length: > MaxText }) errors["shippingDetails"] = [$"Must be {MaxText} characters or fewer."];
        if (eligibleStyles is { Length: > MaxText }) errors["eligibleStyles"] = [$"Must be {MaxText} characters or fewer."];
        if (CompetitionCategories.Validate(categories) is { } categoryError) errors["categories"] = [categoryError];
        if (notes is { Length: > MaxText }) errors["notes"] = [$"Notes must be {MaxText} characters or fewer."];
        return errors;
    }

    public static bool IsWebAddress(string? value) =>
        value is { Length: <= MaxUrl } && Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && !string.IsNullOrEmpty(uri.Host);

    public static bool IsCurrency(string value) => value.Trim().Length == 3 && value.Trim().All(char.IsAsciiLetter);

    public static Dictionary<string, string[]> Version(Dictionary<string, string[]> errors, string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) errors["version"] = ["Version is required."];
        return errors;
    }

    public static Dictionary<string, string[]> Entry(string? category, string? style, string? status, string? notes, bool allowJudged)
    {
        var errors = new Dictionary<string, string[]>();
        if (category is { Length: > MaxName }) errors["category"] = [$"Category must be {MaxName} characters or fewer."];
        if (style is { Length: > MaxName }) errors["style"] = [$"Style must be {MaxName} characters or fewer."];
        if (status is not null && !(status is EntryStatus.Planned or EntryStatus.Entered || (allowJudged && status == EntryStatus.Judged)))
            errors["status"] = ["Must be planned or entered. Record a result to mark an entry judged."];
        if (notes is { Length: > MaxText }) errors["notes"] = [$"Notes must be {MaxText} characters or fewer."];
        return errors;
    }

    public static Dictionary<string, string[]> Result(string? medal, int? placing, decimal? score, string? resultNotes)
    {
        var errors = new Dictionary<string, string[]>();
        if (medal is not null && !Medals.IsValid(medal)) errors["medal"] = ["Must be gold, silver or bronze."];
        if (placing is < 1 or > 9999) errors["placing"] = ["Must be a whole number from 1 to 9999."];
        if (score is < 0 or > 100) errors["score"] = ["Must be from 0 to 100."];
        if (resultNotes is { Length: > MaxText }) errors["resultNotes"] = [$"Must be {MaxText} characters or fewer."];
        return errors;
    }

    public static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

public sealed class CompetitionValidators :
    IValidator<CreateCompetitionCommand>, IValidator<UpdateCompetitionCommand>, IValidator<RetireCompetitionCommand>,
    IValidator<RestoreCompetitionCommand>, IValidator<ResetDeadlinesCommand>, IValidator<CreateEntryCommand>,
    IValidator<UpdateEntryCommand>, IValidator<RecordResultCommand>, IValidator<RetireEntryCommand>, IValidator<RestoreEntryCommand>,
    IValidator<AddScoresheetCommand>, IValidator<RemoveScoresheetCommand>
{
    public IReadOnlyDictionary<string, string[]> Validate(CreateCompetitionCommand c) =>
        CompetitionValidation.Competition(c.Name, c.Location, c.Website, c.EntryFee, c.FeeCurrency, c.MaxEntries, c.ShippingDetails, c.EligibleStyles, c.Categories, c.Notes);

    public IReadOnlyDictionary<string, string[]> Validate(UpdateCompetitionCommand c) =>
        CompetitionValidation.Version(
            CompetitionValidation.Competition(c.Name, c.Location, c.Website, c.EntryFee, c.FeeCurrency, c.MaxEntries, c.ShippingDetails, c.EligibleStyles, c.Categories, c.Notes),
            c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(RetireCompetitionCommand c) => CompetitionValidation.Version(new(), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(RestoreCompetitionCommand c) => CompetitionValidation.Version(new(), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(ResetDeadlinesCommand c)
    {
        var errors = CompetitionValidation.Version(new(), c.Version);
        if (c.Fields is null || c.Fields.Count == 0) errors["fields"] = ["Say which dates to reset: conditionBy, brewBy."];
        else if (c.Fields.Any(f => f is not (ResetFields.ConditionBy or ResetFields.BrewBy))) errors["fields"] = ["Each must be conditionBy or brewBy."];
        return errors;
    }

    public IReadOnlyDictionary<string, string[]> Validate(CreateEntryCommand c)
    {
        var errors = CompetitionValidation.Entry(c.Category, c.Style, c.Status, c.Notes, allowJudged: false);
        if (c.BrewId is null == string.IsNullOrWhiteSpace(c.BfBatchId)) errors["brewId"] = ["Give either a brew or a Brewfather batch."];
        return errors;
    }

    public IReadOnlyDictionary<string, string[]> Validate(UpdateEntryCommand c) =>
        CompetitionValidation.Version(CompetitionValidation.Entry(c.Category, c.Style, c.Status, c.Notes, allowJudged: true), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(RecordResultCommand c) =>
        CompetitionValidation.Version(CompetitionValidation.Result(c.Medal, c.Placing, c.Score, c.ResultNotes), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(RetireEntryCommand c) => CompetitionValidation.Version(new(), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(RestoreEntryCommand c) => CompetitionValidation.Version(new(), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(AddScoresheetCommand c)
    {
        var errors = new Dictionary<string, string[]>();
        if (!CompetitionValidation.IsWebAddress(c.Url)) errors["url"] = ["Use a web address starting with http:// or https://."];
        if (c.Title is { Length: > CompetitionValidation.MaxName }) errors["title"] = [$"Title must be {CompetitionValidation.MaxName} characters or fewer."];
        return errors;
    }

    public IReadOnlyDictionary<string, string[]> Validate(RemoveScoresheetCommand c) => new Dictionary<string, string[]>();
}

public static class ResetFields
{
    public const string ConditionBy = "conditionBy";
    public const string BrewBy = "brewBy";
}

// ---- Competition handlers -------------------------------------------------------------------------------------

public sealed class CreateCompetitionHandler(BrewTrackDb db, CompetitionSupport support) : ICommandHandler<CreateCompetitionCommand, CompetitionDto>
{
    public async Task<CompetitionDto> HandleAsync(CreateCompetitionCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var at = RowJson.Micro(scope.At);
        var row = new CompetitionRow { Id = Guid.CreateVersion7(), CreatedAt = at, UpdatedAt = at };
        await CompetitionFields.ApplyAsync(row, support, command.Name, command.Location, command.Website, command.EntryFee, command.FeeCurrency,
            command.MaxEntries, command.ShippingDetails, command.EligibleStyles, command.Categories, command.EntryDeadline, command.JudgingDate,
            command.ShippingDeadline, command.ConditionBy, command.BrewBy, command.CountsTowardBoty, command.Notes, cancellationToken);
        db.Competitions.Add(row);
        scope.Record("competition", row.Id, AuditActions.Create, null, RowMapper<CompetitionRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return await support.DtoAsync(row, cancellationToken);
    }
}

public sealed class UpdateCompetitionHandler(BrewTrackDb db, CompetitionSupport support) : ICommandHandler<UpdateCompetitionCommand, CompetitionDto>
{
    public async Task<CompetitionDto> HandleAsync(UpdateCompetitionCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireCompetitionAsync(command.Id, cancellationToken);
        await support.CheckCompetitionVersionAsync(command.Version, row, cancellationToken);
        var before = RowMapper<CompetitionRow>.ToJson(row);
        await CompetitionFields.ApplyAsync(row, support, command.Name, command.Location, command.Website, command.EntryFee, command.FeeCurrency,
            command.MaxEntries, command.ShippingDetails, command.EligibleStyles, command.Categories, command.EntryDeadline, command.JudgingDate,
            command.ShippingDeadline, command.ConditionBy, command.BrewBy, command.CountsTowardBoty, command.Notes, cancellationToken);
        if (JsonNode.DeepEquals(before, RowMapper<CompetitionRow>.ToJson(row))) return await support.DtoAsync(row, cancellationToken);

        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("competition", row.Id, AuditActions.Update, before, RowMapper<CompetitionRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return await support.DtoAsync(row, cancellationToken);
    }
}

/// <summary>Copies the fields onto a row and works out the deadline chain, so create and update cannot disagree.</summary>
internal static class CompetitionFields
{
    public static async Task ApplyAsync(
        CompetitionRow row, CompetitionSupport support, string name, string? location, string? website, decimal? entryFee, string? feeCurrency,
        int? maxEntries, string? shippingDetails, string? eligibleStyles, IReadOnlyList<CompetitionCategory>? categories, DateOnly? entryDeadline, DateOnly? judgingDate,
        DateOnly? shippingDeadline, DateOnly? conditionBy, DateOnly? brewBy, bool? countsTowardBoty, string? notes, CancellationToken cancellationToken)
    {
        row.Name = name.Trim();
        row.Location = CompetitionValidation.Blank(location);
        row.Website = CompetitionValidation.Blank(website);
        row.EntryFee = entryFee is { } fee ? Math.Round(fee, 2) : null;
        row.FeeCurrency = CompetitionValidation.Blank(feeCurrency)?.ToUpperInvariant();
        row.MaxEntries = maxEntries;
        row.ShippingDetails = CompetitionValidation.Blank(shippingDetails);
        row.EligibleStyles = CompetitionValidation.Blank(eligibleStyles);
        row.Categories = CompetitionCategories.Serialise(categories);
        row.EntryDeadline = entryDeadline;
        row.JudgingDate = judgingDate;
        row.ShippingDeadline = shippingDeadline;
        row.CountsTowardBoty = countsTowardBoty ?? true;
        row.Notes = CompetitionValidation.Blank(notes);

        // A date the user typed is kept as it is (manual); one left empty follows the shipping deadline (V21).
        row.ConditionByIsManual = conditionBy is not null;
        row.BrewByIsManual = brewBy is not null;
        row.ConditionBy = conditionBy;
        row.BrewBy = brewBy;
        await RecalculateAsync(row, support, cancellationToken);
    }

    /// <summary>Stores the calculated dates for every date that is not manual.</summary>
    public static async Task RecalculateAsync(CompetitionRow row, CompetitionSupport support, CancellationToken cancellationToken)
    {
        var chain = await support.ChainAsync(row, cancellationToken);
        row.ConditionBy = chain.ConditionBy;
        row.BrewBy = chain.BrewBy;
    }
}

public sealed class RetireCompetitionHandler(BrewTrackDb db, CompetitionSupport support) : ICommandHandler<RetireCompetitionCommand, CompetitionDto>
{
    public async Task<CompetitionDto> HandleAsync(RetireCompetitionCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireCompetitionAsync(command.Id, cancellationToken);
        await support.CheckCompetitionVersionAsync(command.Version, row, cancellationToken);
        if (row.RetiredAt is not null)
            throw AppException.Conflict("COMPETITION_RETIRED", "Competition is already archived", $"{row.Name} is already archived.");

        var before = RowMapper<CompetitionRow>.ToJson(row);
        row.RetiredAt = RowJson.Micro(scope.At);
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("competition", row.Id, AuditActions.Retire, before, RowMapper<CompetitionRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return await support.DtoAsync(row, cancellationToken);
    }
}

public sealed class RestoreCompetitionHandler(BrewTrackDb db, CompetitionSupport support) : ICommandHandler<RestoreCompetitionCommand, CompetitionDto>
{
    public async Task<CompetitionDto> HandleAsync(RestoreCompetitionCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireCompetitionAsync(command.Id, cancellationToken);
        await support.CheckCompetitionVersionAsync(command.Version, row, cancellationToken);
        if (row.RetiredAt is null) return await support.DtoAsync(row, cancellationToken);

        var before = RowMapper<CompetitionRow>.ToJson(row);
        row.RetiredAt = null;
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("competition", row.Id, AuditActions.Restore, before, RowMapper<CompetitionRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return await support.DtoAsync(row, cancellationToken);
    }
}

public sealed class ResetDeadlinesHandler(BrewTrackDb db, CompetitionSupport support) : ICommandHandler<ResetDeadlinesCommand, CompetitionDto>
{
    public async Task<CompetitionDto> HandleAsync(ResetDeadlinesCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireCompetitionAsync(command.Id, cancellationToken);
        await support.CheckCompetitionVersionAsync(command.Version, row, cancellationToken);

        var before = RowMapper<CompetitionRow>.ToJson(row);
        if (command.Fields.Contains(ResetFields.ConditionBy)) row.ConditionByIsManual = false;
        if (command.Fields.Contains(ResetFields.BrewBy)) row.BrewByIsManual = false;
        await CompetitionFields.RecalculateAsync(row, support, cancellationToken);
        if (JsonNode.DeepEquals(before, RowMapper<CompetitionRow>.ToJson(row))) return await support.DtoAsync(row, cancellationToken);

        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("competition", row.Id, AuditActions.Update, before, RowMapper<CompetitionRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return await support.DtoAsync(row, cancellationToken);
    }
}

// ---- Entry handlers -------------------------------------------------------------------------------------------

public sealed class CreateEntryHandler(BrewTrackDb db, CompetitionSupport support, BrewSupport brews, BrewFromBatch fromBatch)
    : ICommandHandler<CreateEntryCommand, EntryDto>
{
    public async Task<EntryDto> HandleAsync(CreateEntryCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var competition = await support.RequireActiveCompetitionAsync(command.CompetitionId, cancellationToken);

        BrewRow brew;
        if (command.BrewId is { } brewId)
        {
            brew = await brews.RequireBrewAsync(brewId, cancellationToken);
            if (brew.DeletedAt is not null) throw AppException.NotFound("That brew has been deleted.");
        }
        else
        {
            (brew, _) = await fromBatch.EnsureAsync(command.BfBatchId!, scope, cancellationToken);
        }

        CompetitionCategories.CheckEntry(competition, command.Category, command.Style);

        var at = RowJson.Micro(scope.At);
        var row = new CompetitionEntryRow
        {
            Id = Guid.CreateVersion7(),
            CompetitionId = competition.Id,
            BrewId = brew.Id,
            Category = CompetitionValidation.Blank(command.Category),
            Style = CompetitionValidation.Blank(command.Style),
            Status = command.Status ?? EntryStatus.Planned,
            Notes = CompetitionValidation.Blank(command.Notes),
            CreatedAt = at,
            UpdatedAt = at,
        };
        db.CompetitionEntries.Add(row);
        scope.Record("competition_entry", row.Id, AuditActions.Create, null, RowMapper<CompetitionEntryRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        await Warnings.EntryAsync(scope, db, brews, competition, row, brew, cancellationToken);
        return await support.EntryDtoAsync(row, cancellationToken);
    }
}

/// <summary>The warnings for a saved entry. None of them blocks the save.</summary>
internal static class Warnings
{
    public static async Task EntryAsync(
        CommandScope scope, BrewTrackDb db, BrewSupport brews, CompetitionRow competition, CompetitionEntryRow entry, BrewRow brew,
        CancellationToken cancellationToken)
    {
        var siblings = await db.CompetitionEntries.AsNoTracking()
            .Where(x => x.CompetitionId == competition.Id && x.RetiredAt == null && x.Id != entry.Id).ToListAsync(cancellationToken);
        if (competition.MaxEntries is { } max && siblings.Count + 1 > max)
        {
            scope.Warn(new Warning("COMPETITION_ENTRY_LIMIT",
                $"{competition.Name} allows {max} {(max == 1 ? "entry" : "entries")}, and now has {siblings.Count + 1}.", "competition", competition.Id, null));
        }

        var duplicate = siblings.FirstOrDefault(x => x.BrewId == brew.Id &&
            string.Equals(x.Category ?? "", entry.Category ?? "", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.Style ?? "", entry.Style ?? "", StringComparison.OrdinalIgnoreCase));
        if (duplicate is not null)
        {
            scope.Warn(new Warning("ENTRY_DUPLICATE",
                $"{brew.Name} is already entered in {competition.Name}{(entry.Category is null ? "" : $" in {entry.Category}")}.", "competition_entry", entry.Id, [duplicate.Id]));
        }

        if (entry.Status != EntryStatus.Judged && competition.EntryDeadline is { } deadline && deadline < await brews.TodayAsync(cancellationToken))
        {
            scope.Warn(new Warning("ENTRY_DEADLINE_PASSED",
                $"The entry deadline for {competition.Name} was {deadline:d MMM yyyy}.", "competition", competition.Id, null));
        }
    }
}

public sealed class UpdateEntryHandler(BrewTrackDb db, CompetitionSupport support, BrewSupport brews) : ICommandHandler<UpdateEntryCommand, EntryDto>
{
    public async Task<EntryDto> HandleAsync(UpdateEntryCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireEntryAsync(command.Id, cancellationToken);
        await support.CheckEntryVersionAsync(command.Version, row, cancellationToken);
        var competition = command.CompetitionId == row.CompetitionId
            ? await support.RequireCompetitionAsync(row.CompetitionId, cancellationToken)
            : await support.RequireActiveCompetitionAsync(command.CompetitionId, cancellationToken);

        var before = RowMapper<CompetitionEntryRow>.ToJson(row);
        // Only an entry moved to another competition, category or style has to match what the competition has set up, so an old
        // entry can still be edited (result, notes, status) after the competition changes its categories.
        var category = CompetitionValidation.Blank(command.Category);
        var style = CompetitionValidation.Blank(command.Style);
        if (competition.Id != row.CompetitionId || category != row.Category || style != row.Style)
            CompetitionCategories.CheckEntry(competition, category, style);
        row.CompetitionId = competition.Id;
        row.Category = category;
        row.Style = style;
        row.Notes = CompetitionValidation.Blank(command.Notes);
        // A judged entry stays judged. A result is recorded or cleared through RecordResult.
        if (row.Status != EntryStatus.Judged) row.Status = command.Status == EntryStatus.Judged ? row.Status : command.Status;
        if (JsonNode.DeepEquals(before, RowMapper<CompetitionEntryRow>.ToJson(row))) return await support.EntryDtoAsync(row, cancellationToken);

        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("competition_entry", row.Id, AuditActions.Update, before, RowMapper<CompetitionEntryRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        var brew = await db.Brews.AsNoTracking().FirstAsync(b => b.Id == row.BrewId, cancellationToken);
        await Warnings.EntryAsync(scope, db, brews, competition, row, brew, cancellationToken);
        return await support.EntryDtoAsync(row, cancellationToken);
    }
}

public sealed class RecordResultHandler(BrewTrackDb db, CompetitionSupport support) : ICommandHandler<RecordResultCommand, EntryDto>
{
    public async Task<EntryDto> HandleAsync(RecordResultCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireEntryAsync(command.Id, cancellationToken);
        await support.CheckEntryVersionAsync(command.Version, row, cancellationToken);
        if (row.RetiredAt is not null)
            throw AppException.Conflict("ENTRY_RETIRED", "Entry is withdrawn", "Restore the entry before recording a result.");

        var before = RowMapper<CompetitionEntryRow>.ToJson(row);
        var notes = CompetitionValidation.Blank(command.ResultNotes);
        var empty = command.Medal is null && command.Placing is null && command.Score is null && notes is null;
        row.Medal = command.Medal;
        row.Placing = command.Placing;
        row.Score = command.Score is { } score ? Math.Round(score, 2) : null;
        row.ResultNotes = notes;
        row.Status = empty ? EntryStatus.Entered : EntryStatus.Judged;
        if (JsonNode.DeepEquals(before, RowMapper<CompetitionEntryRow>.ToJson(row))) return await support.EntryDtoAsync(row, cancellationToken);

        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("competition_entry", row.Id, AuditActions.Update, before, RowMapper<CompetitionEntryRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return await support.EntryDtoAsync(row, cancellationToken);
    }
}

public sealed class RetireEntryHandler(BrewTrackDb db, CompetitionSupport support) : ICommandHandler<RetireEntryCommand, EntryDto>
{
    public async Task<EntryDto> HandleAsync(RetireEntryCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireEntryAsync(command.Id, cancellationToken);
        await support.CheckEntryVersionAsync(command.Version, row, cancellationToken);
        if (row.RetiredAt is not null)
            throw AppException.Conflict("ENTRY_RETIRED", "Entry is already withdrawn", "This entry is already withdrawn.");

        var before = RowMapper<CompetitionEntryRow>.ToJson(row);
        row.RetiredAt = RowJson.Micro(scope.At);
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("competition_entry", row.Id, AuditActions.Retire, before, RowMapper<CompetitionEntryRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return await support.EntryDtoAsync(row, cancellationToken);
    }
}

public sealed class RestoreEntryHandler(BrewTrackDb db, CompetitionSupport support) : ICommandHandler<RestoreEntryCommand, EntryDto>
{
    public async Task<EntryDto> HandleAsync(RestoreEntryCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireEntryAsync(command.Id, cancellationToken);
        await support.CheckEntryVersionAsync(command.Version, row, cancellationToken);
        if (row.RetiredAt is null) return await support.EntryDtoAsync(row, cancellationToken);

        var before = RowMapper<CompetitionEntryRow>.ToJson(row);
        row.RetiredAt = null;
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("competition_entry", row.Id, AuditActions.Restore, before, RowMapper<CompetitionEntryRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return await support.EntryDtoAsync(row, cancellationToken);
    }
}

// ---- Scoresheet handlers --------------------------------------------------------------------------------------

public sealed class AddScoresheetHandler(BrewTrackDb db, CompetitionSupport support) : ICommandHandler<AddScoresheetCommand, ScoresheetDto>
{
    public async Task<ScoresheetDto> HandleAsync(AddScoresheetCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var entry = await support.RequireEntryAsync(command.EntryId, cancellationToken);
        var url = command.Url.Trim();
        if (await db.ScoresheetLinks.AnyAsync(x => x.EntryId == entry.Id && x.Url == url, cancellationToken))
        {
            throw AppException.Conflict("SCORESHEET_EXISTS", "Link already added", "That scoresheet is already linked to this entry.",
                new Dictionary<string, string[]> { ["url"] = ["Already linked to this entry."] });
        }

        var at = RowJson.Micro(scope.At);
        var row = new ScoresheetLinkRow { Id = Guid.CreateVersion7(), EntryId = entry.Id, Url = url, Title = CompetitionValidation.Blank(command.Title), CreatedAt = at, UpdatedAt = at };
        db.ScoresheetLinks.Add(row);
        scope.Record("scoresheet_link", row.Id, AuditActions.Create, null, RowMapper<ScoresheetLinkRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return ScoresheetDto.From(row);
    }
}

public sealed class RemoveScoresheetHandler(BrewTrackDb db, CompetitionSupport support) : ICommandHandler<RemoveScoresheetCommand, ScoresheetDto>
{
    public async Task<ScoresheetDto> HandleAsync(RemoveScoresheetCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireScoresheetAsync(command.Id, cancellationToken);
        var dto = ScoresheetDto.From(row);
        scope.Record("scoresheet_link", row.Id, AuditActions.Delete, RowMapper<ScoresheetLinkRow>.ToJson(row), null);
        db.ScoresheetLinks.Remove(row);
        await db.SaveChangesAsync(cancellationToken);
        return dto;
    }
}
