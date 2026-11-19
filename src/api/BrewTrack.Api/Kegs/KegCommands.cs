using BrewTrack.Api.Brews;
using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.Api.Platform.Rows;
using BrewTrack.Api.Taps;
using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Kegs;

// ---- Commands -------------------------------------------------------------------------------------------------

public sealed record CreateKegCommand(string Name, decimal VolumeL, string Type, string? Notes) : ICommand<KegDto>;

public sealed record UpdateKegCommand(Guid Id, string Name, decimal VolumeL, string Type, string? Notes, string Version) : ICommand<KegDto>;

public sealed record RetireKegCommand(Guid Id, string Version) : ICommand<KegDto>;

public sealed record RestoreKegCommand(Guid Id, string Version) : ICommand<KegDto>;

public sealed record ReorderKegsCommand(IReadOnlyList<Guid> Ids) : ICommand<IReadOnlyList<KegDto>>;

public sealed record CreateFillCommand(
    Guid KegId, Guid? BrewId, string? Label, decimal VolumeL, DateOnly FilledWeek, DateOnly? ExpectedEmptyWeek,
    string? Status, string? Notes) : ICommand<KegFillDto>;

public sealed record SplitBrewFillsCommand(Guid BrewId, IReadOnlyList<SplitFillItem> Fills) : ICommand<IReadOnlyList<KegFillDto>>;

public sealed record UpdateFillCommand(
    Guid Id, Guid KegId, Guid? BrewId, string? Label, decimal VolumeL, DateOnly FilledWeek, DateOnly? ExpectedEmptyWeek,
    string Status, DateOnly? EmptiedWeek, string? Notes, string Version) : ICommand<KegFillDto>;

public sealed record EmptyFillCommand(Guid Id, DateOnly? EmptiedWeek, string Version) : ICommand<KegFillDto>;

public sealed record DeleteFillCommand(Guid Id, string Version) : ICommand<KegFillDto>;

public sealed record LoanKegCommand(Guid KegId, string Borrower, DateOnly DateOut, DateOnly ExpectedReturn, string? Notes) : ICommand<KegLoanDto>;

public sealed record UpdateLoanCommand(Guid Id, string Borrower, DateOnly DateOut, DateOnly ExpectedReturn, string? Notes, string Version) : ICommand<KegLoanDto>;

public sealed record ReturnLoanCommand(Guid Id, DateOnly? ReturnedOn, string Version) : ICommand<KegLoanDto>;

// ---- Validation -----------------------------------------------------------------------------------------------

/// <summary>Field rules shared by the keg, fill and loan commands.</summary>
public static class KegValidation
{
    public const int MaxName = 80;
    public const int MaxType = 40;
    public const int MaxLabel = 120;
    public const int MaxBorrower = 80;

    public static Dictionary<string, string[]> Keg(string? name, decimal volumeL, string? type, string? notes)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(name)) errors["name"] = ["Name is required."];
        else if (name.Trim().Length > MaxName) errors["name"] = [$"Name must be {MaxName} characters or fewer."];
        if (volumeL <= 0 || volumeL > KegRules.MaxVolume) errors["volumeL"] = ["Volume must be more than 0 litres."];
        if (string.IsNullOrWhiteSpace(type)) errors["type"] = ["Type is required."];
        else if (type.Trim().Length > MaxType) errors["type"] = [$"Type must be {MaxType} characters or fewer."];
        if (notes is { Length: > 2000 }) errors["notes"] = ["Notes must be 2000 characters or fewer."];
        return errors;
    }

    /// <summary>Fill fields. Throws <c>NOT_A_MONDAY</c> for a week value that is not a Monday, returns field messages for the rest.</summary>
    public static Dictionary<string, string[]> Fill(
        Guid? brewId, string? label, decimal volumeL, DateOnly filled, DateOnly? expectedEmpty, string? status, DateOnly? emptied, string? notes)
    {
        var errors = new Dictionary<string, string[]>();
        Monday(filled, "filledWeek");
        if (expectedEmpty is { } e) Monday(e, "expectedEmptyWeek");
        if (emptied is { } m) Monday(m, "emptiedWeek");

        if (brewId is null && string.IsNullOrWhiteSpace(label)) errors["label"] = ["Give a brew, or a name for the beer."];
        if (label is { Length: > MaxLabel }) errors["label"] = [$"Name must be {MaxLabel} characters or fewer."];
        if (volumeL <= 0 || volumeL > KegRules.MaxVolume) errors["volumeL"] = ["Volume must be more than 0 litres."];
        if (expectedEmpty is { } ee && ee < filled) errors["expectedEmptyWeek"] = ["Cannot be before the week it is filled."];
        if (emptied is { } em && em < filled) errors["emptiedWeek"] = ["Cannot be before the week it is filled."];
        if (status is not null && !FillStatus.IsValid(status)) errors["status"] = ["Must be planned, filled or emptied."];
        if (notes is { Length: > 2000 }) errors["notes"] = ["Notes must be 2000 characters or fewer."];
        return errors;
    }

    public static void Monday(DateOnly date, string field)
    {
        if (IsoWeek.IsMonday(date)) return;
        throw new AppException("NOT_A_MONDAY", 400, "Weeks start on a Monday", $"{date:yyyy-MM-dd} is not a Monday.",
            new Dictionary<string, string[]> { [field] = ["Must be a Monday."] });
    }

    public static Dictionary<string, string[]> Loan(string? borrower, DateOnly dateOut, DateOnly expectedReturn, string? notes)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(borrower)) errors["borrower"] = ["Who has the keg?"];
        else if (borrower.Trim().Length > MaxBorrower) errors["borrower"] = [$"Must be {MaxBorrower} characters or fewer."];
        if (expectedReturn < dateOut) errors["expectedReturn"] = ["Cannot be before the date the keg went out."];
        if (notes is { Length: > 2000 }) errors["notes"] = ["Notes must be 2000 characters or fewer."];
        return errors;
    }

    public static Dictionary<string, string[]> Version(Dictionary<string, string[]> errors, string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) errors["version"] = ["Version is required."];
        return errors;
    }

    public static Dictionary<string, string[]> Ids(IReadOnlyList<Guid>? ids, string what)
    {
        var errors = new Dictionary<string, string[]>();
        if (ids is null || ids.Count == 0) errors["ids"] = [$"Give the complete ordered list of {what} ids."];
        else if (ids.Distinct().Count() != ids.Count) errors["ids"] = ["An id is listed twice."];
        return errors;
    }

    public static AppException Invalid(string field, string message) =>
        AppException.Validation(new Dictionary<string, string[]> { [field] = [message] });

    public static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

public sealed class KegValidators :
    IValidator<CreateKegCommand>, IValidator<UpdateKegCommand>, IValidator<RetireKegCommand>, IValidator<RestoreKegCommand>,
    IValidator<ReorderKegsCommand>, IValidator<CreateFillCommand>, IValidator<SplitBrewFillsCommand>, IValidator<UpdateFillCommand>,
    IValidator<EmptyFillCommand>, IValidator<DeleteFillCommand>, IValidator<LoanKegCommand>, IValidator<UpdateLoanCommand>,
    IValidator<ReturnLoanCommand>
{
    public IReadOnlyDictionary<string, string[]> Validate(CreateKegCommand c) => KegValidation.Keg(c.Name, c.VolumeL, c.Type, c.Notes);

    public IReadOnlyDictionary<string, string[]> Validate(UpdateKegCommand c) =>
        KegValidation.Version(KegValidation.Keg(c.Name, c.VolumeL, c.Type, c.Notes), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(RetireKegCommand c) => KegValidation.Version(new(), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(RestoreKegCommand c) => KegValidation.Version(new(), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(ReorderKegsCommand c) => KegValidation.Ids(c.Ids, "keg");

    public IReadOnlyDictionary<string, string[]> Validate(CreateFillCommand c) =>
        KegValidation.Fill(c.BrewId, c.Label, c.VolumeL, c.FilledWeek, c.ExpectedEmptyWeek, c.Status ?? FillStatus.Planned, null, c.Notes);

    public IReadOnlyDictionary<string, string[]> Validate(SplitBrewFillsCommand c)
    {
        if (c.Fills is null || c.Fills.Count == 0) return new Dictionary<string, string[]> { ["fills"] = ["Give at least one fill."] };
        var errors = new Dictionary<string, string[]>();
        for (var i = 0; i < c.Fills.Count; i++)
        {
            var f = c.Fills[i];
            foreach (var (key, messages) in KegValidation.Fill(c.BrewId, null, f.VolumeL, f.FilledWeek, f.ExpectedEmptyWeek, f.Status ?? FillStatus.Planned, null, f.Notes))
                errors[$"fills[{i}].{key}"] = messages;
        }
        return errors;
    }

    public IReadOnlyDictionary<string, string[]> Validate(UpdateFillCommand c) =>
        KegValidation.Version(
            KegValidation.Fill(c.BrewId, c.Label, c.VolumeL, c.FilledWeek, c.ExpectedEmptyWeek, c.Status, c.EmptiedWeek, c.Notes), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(EmptyFillCommand c)
    {
        if (c.EmptiedWeek is { } w) KegValidation.Monday(w, "emptiedWeek");
        return KegValidation.Version(new(), c.Version);
    }

    public IReadOnlyDictionary<string, string[]> Validate(DeleteFillCommand c) => KegValidation.Version(new(), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(LoanKegCommand c) => KegValidation.Loan(c.Borrower, c.DateOut, c.ExpectedReturn, c.Notes);

    public IReadOnlyDictionary<string, string[]> Validate(UpdateLoanCommand c) =>
        KegValidation.Version(KegValidation.Loan(c.Borrower, c.DateOut, c.ExpectedReturn, c.Notes), c.Version);

    public IReadOnlyDictionary<string, string[]> Validate(ReturnLoanCommand c) => KegValidation.Version(new(), c.Version);
}

// ---- Keg handlers ---------------------------------------------------------------------------------------------

public sealed class CreateKegHandler(BrewTrackDb db, KegSupport support) : ICommandHandler<CreateKegCommand, KegDto>
{
    public async Task<KegDto> HandleAsync(CreateKegCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var name = command.Name.Trim();
        if (await support.KegNameTakenAsync(name, null, cancellationToken)) throw KegSupport.NameTaken(name);

        var at = RowJson.Micro(scope.At);
        var row = new KegRow
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            VolumeL = Math.Round(command.VolumeL, 2),
            Type = command.Type.Trim(),
            Notes = KegValidation.Blank(command.Notes),
            SortOrder = (await db.Kegs.MaxAsync(x => (int?)x.SortOrder, cancellationToken) ?? -1) + 1,
            CreatedAt = at,
            UpdatedAt = at,
        };
        db.Kegs.Add(row);
        scope.Record("keg", row.Id, AuditActions.Create, null, RowMapper<KegRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return KegDto.From(row);
    }
}

public sealed class UpdateKegHandler(BrewTrackDb db, KegSupport support) : ICommandHandler<UpdateKegCommand, KegDto>
{
    public async Task<KegDto> HandleAsync(UpdateKegCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireKegAsync(command.Id, cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "keg", () => KegDto.From(row));
        var name = command.Name.Trim();
        if (row.RetiredAt is null && await support.KegNameTakenAsync(name, row.Id, cancellationToken)) throw KegSupport.NameTaken(name);

        var before = RowMapper<KegRow>.ToJson(row);
        row.Name = name;
        row.VolumeL = Math.Round(command.VolumeL, 2);
        row.Type = command.Type.Trim();
        row.Notes = KegValidation.Blank(command.Notes);
        if (System.Text.Json.Nodes.JsonNode.DeepEquals(before, RowMapper<KegRow>.ToJson(row))) return KegDto.From(row);

        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("keg", row.Id, AuditActions.Update, before, RowMapper<KegRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return KegDto.From(row);
    }
}

public sealed class RetireKegHandler(BrewTrackDb db, KegSupport support) : ICommandHandler<RetireKegCommand, KegDto>
{
    public async Task<KegDto> HandleAsync(RetireKegCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireKegAsync(command.Id, cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "keg", () => KegDto.From(row));
        if (row.RetiredAt is not null) throw AppException.Conflict("KEG_RETIRED", "Keg is already retired", $"{row.Name} is already retired.");

        // Retiring never blocks. The user is told what the keg is still doing, so they can sort it out.
        var live = await db.KegFills.AsNoTracking().Where(x => x.KegId == row.Id && x.Status != FillStatus.Emptied).Select(x => x.Id).ToListAsync(cancellationToken);
        if (live.Count > 0)
            scope.Warn(new Warning("KEG_HAS_OPEN_FILL", $"{row.Name} still has beer in it.", "keg", row.Id, live));
        if (await db.KegLoans.AnyAsync(x => x.KegId == row.Id && x.ReturnedOn == null, cancellationToken))
            scope.Warn(new Warning("KEG_ON_LOAN", $"{row.Name} is out on loan.", "keg", row.Id, null));
        var onTap = await (from a in db.TapAssignments.AsNoTracking()
                           join f in db.KegFills.AsNoTracking() on a.KegFillId equals f.Id
                           where a.ToAt == null && f.KegId == row.Id
                           select a.TapId).ToListAsync(cancellationToken);
        if (onTap.Count > 0)
            scope.Warn(new Warning("KEG_ON_TAP", $"{row.Name} is on a tap.", "keg", row.Id, onTap));

        var before = RowMapper<KegRow>.ToJson(row);
        row.RetiredAt = RowJson.Micro(scope.At);
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("keg", row.Id, AuditActions.Retire, before, RowMapper<KegRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return KegDto.From(row);
    }
}

public sealed class RestoreKegHandler(BrewTrackDb db, KegSupport support) : ICommandHandler<RestoreKegCommand, KegDto>
{
    public async Task<KegDto> HandleAsync(RestoreKegCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireKegAsync(command.Id, cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "keg", () => KegDto.From(row));
        if (row.RetiredAt is null) return KegDto.From(row);
        if (await support.KegNameTakenAsync(row.Name, row.Id, cancellationToken)) throw KegSupport.NameTaken(row.Name);

        var before = RowMapper<KegRow>.ToJson(row);
        row.RetiredAt = null;
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("keg", row.Id, AuditActions.Restore, before, RowMapper<KegRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return KegDto.From(row);
    }
}

public sealed class ReorderKegsHandler(BrewTrackDb db) : ICommandHandler<ReorderKegsCommand, IReadOnlyList<KegDto>>
{
    public async Task<IReadOnlyList<KegDto>> HandleAsync(ReorderKegsCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var active = await db.Kegs.Where(x => x.RetiredAt == null).ToListAsync(cancellationToken);
        if (!TapRules.IsCompleteOrder(active.Select(x => x.Id).ToList(), command.Ids))
            throw KegValidation.Invalid("ids", "Must list every active keg exactly once.");

        var byId = active.ToDictionary(x => x.Id);
        for (var position = 0; position < command.Ids.Count; position++)
        {
            var row = byId[command.Ids[position]];
            if (row.SortOrder == position) continue;
            var before = RowMapper<KegRow>.ToJson(row);
            row.SortOrder = position;
            row.UpdatedAt = RowJson.Micro(scope.At);
            scope.Record("keg", row.Id, AuditActions.Update, before, RowMapper<KegRow>.ToJson(row));
        }
        await db.SaveChangesAsync(cancellationToken);
        return command.Ids.Select(id => KegDto.From(byId[id])).ToList();
    }
}

// ---- Fill handlers --------------------------------------------------------------------------------------------

public sealed class CreateFillHandler(BrewTrackDb db, KegSupport support, BrewSupport brews)
    : ICommandHandler<CreateFillCommand, KegFillDto>
{
    public async Task<KegFillDto> HandleAsync(CreateFillCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var keg = await support.RequireActiveKegAsync(command.KegId, cancellationToken);
        if (command.BrewId is { } brewId) await brews.RequireBrewAsync(brewId, cancellationToken);

        var status = command.Status ?? FillStatus.Planned;
        var (resolved, emptied) = KegRules.ResolveEmptied(status, null, command.FilledWeek, await brews.CurrentMondayAsync(cancellationToken));
        var at = RowJson.Micro(scope.At);
        var row = new KegFillRow
        {
            Id = Guid.CreateVersion7(),
            KegId = keg.Id,
            BrewId = command.BrewId,
            Label = KegValidation.Blank(command.Label),
            VolumeL = Math.Round(command.VolumeL, 2),
            FilledWeek = command.FilledWeek,
            ExpectedEmptyWeek = command.ExpectedEmptyWeek,
            Status = resolved,
            EmptiedWeek = emptied,
            Notes = KegValidation.Blank(command.Notes),
            CreatedAt = at,
            UpdatedAt = at,
        };
        db.KegFills.Add(row);
        scope.Record("keg_fill", row.Id, AuditActions.Create, null, RowMapper<KegFillRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        await support.WarnFillAsync(scope, row, keg, cancellationToken);
        return await support.FillDtoAsync(row, cancellationToken);
    }
}

/// <summary>Splits one batch across several kegs in one command (K8). Undoing it takes every fill back out.</summary>
public sealed class SplitBrewFillsHandler(BrewTrackDb db, KegSupport support, BrewSupport brews)
    : ICommandHandler<SplitBrewFillsCommand, IReadOnlyList<KegFillDto>>
{
    public async Task<IReadOnlyList<KegFillDto>> HandleAsync(SplitBrewFillsCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        await brews.RequireBrewAsync(command.BrewId, cancellationToken);
        var monday = await brews.CurrentMondayAsync(cancellationToken);
        var at = RowJson.Micro(scope.At);
        var made = new List<(KegFillRow Fill, KegRow Keg)>();
        foreach (var item in command.Fills)
        {
            var keg = await support.RequireActiveKegAsync(item.KegId, cancellationToken);
            var (status, emptied) = KegRules.ResolveEmptied(item.Status ?? FillStatus.Planned, null, item.FilledWeek, monday);
            var row = new KegFillRow
            {
                Id = Guid.CreateVersion7(),
                KegId = keg.Id,
                BrewId = command.BrewId,
                VolumeL = Math.Round(item.VolumeL, 2),
                FilledWeek = item.FilledWeek,
                ExpectedEmptyWeek = item.ExpectedEmptyWeek,
                Status = status,
                EmptiedWeek = emptied,
                Notes = KegValidation.Blank(item.Notes),
                CreatedAt = at,
                UpdatedAt = at,
            };
            db.KegFills.Add(row);
            scope.Record("keg_fill", row.Id, AuditActions.Create, null, RowMapper<KegFillRow>.ToJson(row));
            made.Add((row, keg));
        }
        await db.SaveChangesAsync(cancellationToken);

        var dtos = new List<KegFillDto>();
        foreach (var (fill, keg) in made)
        {
            await support.WarnFillAsync(scope, fill, keg, cancellationToken);
            dtos.Add(await support.FillDtoAsync(fill, cancellationToken));
        }
        return dtos;
    }
}

public sealed class UpdateFillHandler(BrewTrackDb db, KegSupport support, BrewSupport brews)
    : ICommandHandler<UpdateFillCommand, KegFillDto>
{
    public async Task<KegFillDto> HandleAsync(UpdateFillCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireFillAsync(command.Id, cancellationToken);
        var current = await support.FillDtoAsync(row, cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "fill", () => current);
        var keg = command.KegId == row.KegId
            ? await support.RequireKegAsync(command.KegId, cancellationToken)
            : await support.RequireActiveKegAsync(command.KegId, cancellationToken);
        if (command.BrewId is { } brewId && brewId != row.BrewId) await brews.RequireBrewAsync(brewId, cancellationToken);

        var before = RowMapper<KegFillRow>.ToJson(row);
        var (status, emptied) = KegRules.ResolveEmptied(command.Status, command.EmptiedWeek, command.FilledWeek, await brews.CurrentMondayAsync(cancellationToken));
        row.KegId = command.KegId;
        row.BrewId = command.BrewId;
        row.Label = KegValidation.Blank(command.Label);
        row.VolumeL = Math.Round(command.VolumeL, 2);
        row.FilledWeek = command.FilledWeek;
        row.ExpectedEmptyWeek = command.ExpectedEmptyWeek;
        row.Status = status;
        row.EmptiedWeek = emptied;
        row.Notes = KegValidation.Blank(command.Notes);
        if (emptied is { } w && w < row.FilledWeek) throw KegValidation.Invalid("emptiedWeek", "Cannot be before the week it is filled.");
        if (System.Text.Json.Nodes.JsonNode.DeepEquals(before, RowMapper<KegFillRow>.ToJson(row))) return await support.FillDtoAsync(row, cancellationToken);

        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("keg_fill", row.Id, AuditActions.Update, before, RowMapper<KegFillRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        await support.WarnFillAsync(scope, row, keg, cancellationToken);
        return await support.FillDtoAsync(row, cancellationToken);
    }
}

public sealed class EmptyFillHandler(BrewTrackDb db, KegSupport support, BrewSupport brews)
    : ICommandHandler<EmptyFillCommand, KegFillDto>
{
    public async Task<KegFillDto> HandleAsync(EmptyFillCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireFillAsync(command.Id, cancellationToken);
        var current = await support.FillDtoAsync(row, cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "fill", () => current);

        var (status, emptied) = KegRules.ResolveEmptied(
            FillStatus.Emptied, command.EmptiedWeek, row.FilledWeek, await brews.CurrentMondayAsync(cancellationToken));
        if (emptied is { } w && w < row.FilledWeek) throw KegValidation.Invalid("emptiedWeek", "Cannot be before the week it is filled.");
        if (row.Status == status && row.EmptiedWeek == emptied) return await support.FillDtoAsync(row, cancellationToken);

        var before = RowMapper<KegFillRow>.ToJson(row);
        row.Status = status;
        row.EmptiedWeek = emptied;
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("keg_fill", row.Id, AuditActions.Update, before, RowMapper<KegFillRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return await support.FillDtoAsync(row, cancellationToken);
    }
}

public sealed class DeleteFillHandler(BrewTrackDb db, KegSupport support) : ICommandHandler<DeleteFillCommand, KegFillDto>
{
    public async Task<KegFillDto> HandleAsync(DeleteFillCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireFillAsync(command.Id, cancellationToken);
        var current = await support.FillDtoAsync(row, cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "fill", () => current);
        if (await db.TapAssignments.AnyAsync(x => x.KegFillId == row.Id, cancellationToken))
        {
            throw AppException.Conflict("FILL_HAS_TAP_HISTORY", "This fill has been on a tap",
                "It cannot be deleted. Mark it emptied instead, so the tap history still makes sense.");
        }

        var dto = current;

        // A queue item that named this fill goes back to "not kegged yet".
        foreach (var item in await db.TapQueueItems.Where(x => x.KegFillId == row.Id).ToListAsync(cancellationToken))
        {
            var before = RowMapper<TapQueueItemRow>.ToJson(item);
            item.KegFillId = null;
            scope.Record("tap_queue_item", item.Id, AuditActions.Update, before, RowMapper<TapQueueItemRow>.ToJson(item));
        }
        await db.SaveChangesAsync(cancellationToken);

        scope.Record("keg_fill", row.Id, AuditActions.Delete, RowMapper<KegFillRow>.ToJson(row), null);
        db.KegFills.Remove(row);
        await db.SaveChangesAsync(cancellationToken);
        return dto;
    }
}

// ---- Loan handlers --------------------------------------------------------------------------------------------

public sealed class LoanKegHandler(BrewTrackDb db, KegSupport support, BrewSupport brews)
    : ICommandHandler<LoanKegCommand, KegLoanDto>
{
    public async Task<KegLoanDto> HandleAsync(LoanKegCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var keg = await support.RequireActiveKegAsync(command.KegId, cancellationToken);
        if (await db.KegLoans.AnyAsync(x => x.KegId == keg.Id && x.ReturnedOn == null, cancellationToken))
        {
            throw AppException.Conflict("KEG_ALREADY_LOANED", "Keg is already out",
                $"{keg.Name} is already on loan. Mark it returned first.");
        }

        var at = RowJson.Micro(scope.At);
        var row = new KegLoanRow
        {
            Id = Guid.CreateVersion7(),
            KegId = keg.Id,
            Borrower = command.Borrower.Trim(),
            DateOut = command.DateOut,
            ExpectedReturn = command.ExpectedReturn,
            Notes = KegValidation.Blank(command.Notes),
            CreatedAt = at,
            UpdatedAt = at,
        };
        db.KegLoans.Add(row);
        scope.Record("keg_loan", row.Id, AuditActions.Create, null, RowMapper<KegLoanRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return KegLoanDto.From(row, keg.Name, await brews.TodayAsync(cancellationToken));
    }
}

public sealed class UpdateLoanHandler(BrewTrackDb db, KegSupport support, BrewSupport brews)
    : ICommandHandler<UpdateLoanCommand, KegLoanDto>
{
    public async Task<KegLoanDto> HandleAsync(UpdateLoanCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireLoanAsync(command.Id, cancellationToken);
        var keg = await support.RequireKegAsync(row.KegId, cancellationToken);
        var today = await brews.TodayAsync(cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "loan", () => KegLoanDto.From(row, keg.Name, today));
        if (row.ReturnedOn is { } returned && returned < command.DateOut)
            throw KegValidation.Invalid("dateOut", "Cannot be after the date the keg came back.");

        var before = RowMapper<KegLoanRow>.ToJson(row);
        row.Borrower = command.Borrower.Trim();
        row.DateOut = command.DateOut;
        row.ExpectedReturn = command.ExpectedReturn;
        row.Notes = KegValidation.Blank(command.Notes);
        if (System.Text.Json.Nodes.JsonNode.DeepEquals(before, RowMapper<KegLoanRow>.ToJson(row))) return KegLoanDto.From(row, keg.Name, today);

        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("keg_loan", row.Id, AuditActions.Update, before, RowMapper<KegLoanRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return KegLoanDto.From(row, keg.Name, today);
    }
}

public sealed class ReturnLoanHandler(BrewTrackDb db, KegSupport support, BrewSupport brews)
    : ICommandHandler<ReturnLoanCommand, KegLoanDto>
{
    public async Task<KegLoanDto> HandleAsync(ReturnLoanCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await support.RequireLoanAsync(command.Id, cancellationToken);
        var keg = await support.RequireKegAsync(row.KegId, cancellationToken);
        var today = await brews.TodayAsync(cancellationToken);
        BrewSupport.CheckVersion(command.Version, row.Version, "loan", () => KegLoanDto.From(row, keg.Name, today));
        if (row.ReturnedOn is not null)
            throw AppException.Conflict("LOAN_ALREADY_RETURNED", "Already returned", $"{row.Borrower} has already returned {keg.Name}.");

        var returnedOn = command.ReturnedOn ?? today;
        if (returnedOn < row.DateOut) throw KegValidation.Invalid("returnedOn", "Cannot be before the date the keg went out.");

        var before = RowMapper<KegLoanRow>.ToJson(row);
        row.ReturnedOn = returnedOn;
        row.UpdatedAt = RowJson.Micro(scope.At);
        scope.Record("keg_loan", row.Id, AuditActions.Update, before, RowMapper<KegLoanRow>.ToJson(row));
        await db.SaveChangesAsync(cancellationToken);
        return KegLoanDto.From(row, keg.Name, today);
    }
}
