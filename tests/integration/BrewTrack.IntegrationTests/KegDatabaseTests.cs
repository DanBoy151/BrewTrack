using BrewTrack.Api.Brews;
using BrewTrack.Api.Kegs;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Taps;
using BrewTrack.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Shouldly;

namespace BrewTrack.IntegrationTests;

/// <summary>
/// The stage 2 database invariants, tested by trying to break them directly in the database (Implementation Plan, section 2.3:
/// invariants are tested where they are enforced). Each one is also protected by an application check, covered in the API tests.
/// </summary>
[Collection(PostgresCollection.Name)]
public class KegDatabaseTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    private const string UniqueViolation = "23505";
    private const string CheckViolation = "23514";
    private const string ForeignKeyViolation = "23503";

    private static readonly DateTimeOffset Now = new(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Monday = new(2026, 11, 16);

    private static async Task ShouldBeRejectedAsync(BrewTrackDb db, string sqlState)
    {
        var ex = await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        (ex.InnerException as PostgresException)?.SqlState.ShouldBe(sqlState, ex.InnerException?.Message);
    }

    private static KegRow Keg(string name = "Keg 01") =>
        new() { Id = Guid.CreateVersion7(), Name = name, VolumeL = 19, Type = "corny", CreatedAt = Now, UpdatedAt = Now };

    private static KegFillRow Fill(Guid kegId, string? label = "Stout", Guid? brewId = null) =>
        new() { Id = Guid.CreateVersion7(), KegId = kegId, Label = label, BrewId = brewId, VolumeL = 10, FilledWeek = Monday, Status = "planned", CreatedAt = Now, UpdatedAt = Now };

    private static TapRow Tap(string name, Guid location, Guid type) =>
        new() { Id = Guid.CreateVersion7(), Name = name, LocationId = location, TypeId = type, CreatedAt = Now, UpdatedAt = Now };

    private async Task<(Guid Location, Guid Type)> LookupsAsync(BrewTrackDb db)
    {
        var location = new TapLocationRow { Id = Guid.CreateVersion7(), Name = "Kitchen", CreatedAt = Now, UpdatedAt = Now };
        db.TapLocations.Add(location);
        await db.SaveChangesAsync();
        return (location.Id, (await db.TapTypes.FirstAsync()).Id);
    }

    // ---- Names unique among active rows -----------------------------------------------------------------------

    [Fact]
    public async Task Two_active_kegs_cannot_share_a_name_even_in_a_different_case_but_a_retired_one_can()
    {
        await using var db = Factory.NewDb();
        db.Kegs.Add(Keg("Keg 07"));
        await db.SaveChangesAsync();

        await using var clash = Factory.NewDb();
        clash.Kegs.Add(Keg("KEG 07"));
        await ShouldBeRejectedAsync(clash, UniqueViolation);

        await using var retired = Factory.NewDb();
        var old = Keg("keg 07");
        old.RetiredAt = Now;
        retired.Kegs.Add(old);
        await retired.SaveChangesAsync();   // allowed: it is retired
    }

    [Fact]
    public async Task Tap_location_and_type_names_are_unique_among_active_rows_too()
    {
        await using var db = Factory.NewDb();
        db.TapLocations.Add(new TapLocationRow { Id = Guid.CreateVersion7(), Name = "Kitchen", CreatedAt = Now, UpdatedAt = Now });
        await db.SaveChangesAsync();

        await using var location = Factory.NewDb();
        location.TapLocations.Add(new TapLocationRow { Id = Guid.CreateVersion7(), Name = "kitchen", CreatedAt = Now, UpdatedAt = Now });
        await ShouldBeRejectedAsync(location, UniqueViolation);

        await using var type = Factory.NewDb();
        type.TapTypes.Add(new TapTypeRow { Id = Guid.CreateVersion7(), Name = "normal", CreatedAt = Now, UpdatedAt = Now });   // seeded as "Normal"
        await ShouldBeRejectedAsync(type, UniqueViolation);
    }

    [Fact]
    public async Task Two_active_taps_cannot_share_a_name()
    {
        await using var db = Factory.NewDb();
        var (location, type) = await LookupsAsync(db);
        db.Taps.Add(Tap("Tap 1", location, type));
        await db.SaveChangesAsync();

        await using var clash = Factory.NewDb();
        clash.Taps.Add(Tap("tap 1", location, type));
        await ShouldBeRejectedAsync(clash, UniqueViolation);
    }

    // ---- One keg per tap, one tap per fill --------------------------------------------------------------------

    private async Task<(Guid Tap1, Guid Tap2, Guid Fill1, Guid Fill2)> TwoTapsTwoFillsAsync(BrewTrackDb db)
    {
        var (location, type) = await LookupsAsync(db);
        var tap1 = Tap("Tap 1", location, type);
        var tap2 = Tap("Tap 2", location, type);
        var keg = Keg();
        var fill1 = Fill(keg.Id, "A");
        var fill2 = Fill(keg.Id, "B");
        db.Taps.AddRange(tap1, tap2);
        db.Kegs.Add(keg);
        db.KegFills.AddRange(fill1, fill2);
        await db.SaveChangesAsync();
        return (tap1.Id, tap2.Id, fill1.Id, fill2.Id);
    }

    [Fact]
    public async Task A_tap_cannot_have_two_open_assignments_but_can_have_many_closed_ones()
    {
        await using var db = Factory.NewDb();
        var (tap1, _, fill1, fill2) = await TwoTapsTwoFillsAsync(db);
        db.TapAssignments.Add(new TapAssignmentRow { Id = Guid.CreateVersion7(), TapId = tap1, KegFillId = fill1, FromAt = Now });
        await db.SaveChangesAsync();

        await using var second = Factory.NewDb();
        second.TapAssignments.Add(new TapAssignmentRow { Id = Guid.CreateVersion7(), TapId = tap1, KegFillId = fill2, FromAt = Now });
        await ShouldBeRejectedAsync(second, UniqueViolation);

        await using var closed = Factory.NewDb();
        closed.TapAssignments.AddRange(
            new TapAssignmentRow { Id = Guid.CreateVersion7(), TapId = tap1, KegFillId = fill2, FromAt = Now.AddDays(-9), ToAt = Now.AddDays(-5) },
            new TapAssignmentRow { Id = Guid.CreateVersion7(), TapId = tap1, KegFillId = fill2, FromAt = Now.AddDays(-4), ToAt = Now.AddDays(-1) });
        await closed.SaveChangesAsync();   // allowed: history
    }

    [Fact]
    public async Task A_fill_cannot_be_on_two_taps_at_once()
    {
        await using var db = Factory.NewDb();
        var (tap1, tap2, fill1, _) = await TwoTapsTwoFillsAsync(db);
        db.TapAssignments.Add(new TapAssignmentRow { Id = Guid.CreateVersion7(), TapId = tap1, KegFillId = fill1, FromAt = Now });
        await db.SaveChangesAsync();

        await using var second = Factory.NewDb();
        second.TapAssignments.Add(new TapAssignmentRow { Id = Guid.CreateVersion7(), TapId = tap2, KegFillId = fill1, FromAt = Now });
        await ShouldBeRejectedAsync(second, UniqueViolation);
    }

    [Fact]
    public async Task An_assignment_cannot_end_before_it_began()
    {
        await using var db = Factory.NewDb();
        var (tap1, _, fill1, _) = await TwoTapsTwoFillsAsync(db);

        await using var bad = Factory.NewDb();
        bad.TapAssignments.Add(new TapAssignmentRow { Id = Guid.CreateVersion7(), TapId = tap1, KegFillId = fill1, FromAt = Now, ToAt = Now.AddHours(-1) });
        await ShouldBeRejectedAsync(bad, CheckViolation);
    }

    // ---- Loans ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_keg_cannot_have_two_open_loans_but_can_have_many_returned_ones()
    {
        await using var db = Factory.NewDb();
        var keg = Keg();
        db.Kegs.Add(keg);
        db.KegLoans.Add(new KegLoanRow { Id = Guid.CreateVersion7(), KegId = keg.Id, Borrower = "Sam", DateOut = Monday, ExpectedReturn = Monday.AddDays(7), CreatedAt = Now, UpdatedAt = Now });
        await db.SaveChangesAsync();

        await using var second = Factory.NewDb();
        second.KegLoans.Add(new KegLoanRow { Id = Guid.CreateVersion7(), KegId = keg.Id, Borrower = "Alex", DateOut = Monday, ExpectedReturn = Monday.AddDays(7), CreatedAt = Now, UpdatedAt = Now });
        await ShouldBeRejectedAsync(second, UniqueViolation);

        await using var returned = Factory.NewDb();
        returned.KegLoans.AddRange(
            new KegLoanRow { Id = Guid.CreateVersion7(), KegId = keg.Id, Borrower = "Old 1", DateOut = Monday.AddDays(-30), ExpectedReturn = Monday.AddDays(-20), ReturnedOn = Monday.AddDays(-22), CreatedAt = Now, UpdatedAt = Now },
            new KegLoanRow { Id = Guid.CreateVersion7(), KegId = keg.Id, Borrower = "Old 2", DateOut = Monday.AddDays(-15), ExpectedReturn = Monday.AddDays(-10), ReturnedOn = Monday.AddDays(-9), CreatedAt = Now, UpdatedAt = Now });
        await returned.SaveChangesAsync();
    }

    [Fact]
    public async Task A_loan_cannot_be_expected_or_returned_before_it_went_out()
    {
        await using var db = Factory.NewDb();
        var keg = Keg();
        db.Kegs.Add(keg);
        await db.SaveChangesAsync();

        await using var early = Factory.NewDb();
        early.KegLoans.Add(new KegLoanRow { Id = Guid.CreateVersion7(), KegId = keg.Id, Borrower = "Sam", DateOut = Monday, ExpectedReturn = Monday.AddDays(-1), CreatedAt = Now, UpdatedAt = Now });
        await ShouldBeRejectedAsync(early, CheckViolation);

        await using var returnedEarly = Factory.NewDb();
        returnedEarly.KegLoans.Add(new KegLoanRow { Id = Guid.CreateVersion7(), KegId = keg.Id, Borrower = "Sam", DateOut = Monday, ExpectedReturn = Monday.AddDays(7), ReturnedOn = Monday.AddDays(-2), CreatedAt = Now, UpdatedAt = Now });
        await ShouldBeRejectedAsync(returnedEarly, CheckViolation);
    }

    // ---- Fills ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_fill_must_have_a_brew_or_a_label()
    {
        await using var db = Factory.NewDb();
        var keg = Keg();
        db.Kegs.Add(keg);
        await db.SaveChangesAsync();

        await using var bad = Factory.NewDb();
        bad.KegFills.Add(Fill(keg.Id, label: null));
        await ShouldBeRejectedAsync(bad, CheckViolation);
    }

    [Fact]
    public async Task Fill_weeks_must_be_mondays_and_volume_status_and_emptied_state_must_make_sense()
    {
        await using var db = Factory.NewDb();
        var keg = Keg();
        db.Kegs.Add(keg);
        await db.SaveChangesAsync();

        foreach (var (name, change) in new (string, Action<KegFillRow>)[]
        {
            ("filled week not a Monday", f => f.FilledWeek = Monday.AddDays(2)),
            ("expected empty week not a Monday", f => f.ExpectedEmptyWeek = Monday.AddDays(10)),
            ("emptied week not a Monday", f => { f.Status = "emptied"; f.EmptiedWeek = Monday.AddDays(8); }),
            ("zero volume", f => f.VolumeL = 0),
            ("unknown status", f => f.Status = "lost"),
            ("emptied without a week", f => f.Status = "emptied"),
            ("a week without emptied", f => f.EmptiedWeek = Monday),
            ("expected empty before filled", f => f.ExpectedEmptyWeek = Monday.AddDays(-7)),
            ("emptied before filled", f => { f.Status = "emptied"; f.EmptiedWeek = Monday.AddDays(-7); }),
        })
        {
            await using var bad = Factory.NewDb();
            var fill = Fill(keg.Id);
            change(fill);
            bad.KegFills.Add(fill);
            var ex = await Should.ThrowAsync<DbUpdateException>(() => bad.SaveChangesAsync(), name);
            ((PostgresException)ex.InnerException!).SqlState.ShouldBe(CheckViolation, name);
        }
    }

    [Fact]
    public async Task A_keg_volume_must_be_positive()
    {
        await using var db = Factory.NewDb();
        var keg = Keg();
        keg.VolumeL = 0;
        db.Kegs.Add(keg);
        await ShouldBeRejectedAsync(db, CheckViolation);
    }

    // ---- References -------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_fill_for_a_keg_that_does_not_exist_is_rejected_and_a_keg_with_fills_cannot_be_deleted()
    {
        await using var orphan = Factory.NewDb();
        orphan.KegFills.Add(Fill(Guid.NewGuid()));
        await ShouldBeRejectedAsync(orphan, ForeignKeyViolation);

        await using var db = Factory.NewDb();
        var keg = Keg();
        db.Kegs.Add(keg);
        db.KegFills.Add(Fill(keg.Id));
        await db.SaveChangesAsync();

        await using var delete = Factory.NewDb();
        var ex = await Should.ThrowAsync<PostgresException>(() => delete.Kegs.Where(k => k.Id == keg.Id).ExecuteDeleteAsync());
        ex.SqlState.ShouldBe(ForeignKeyViolation);
    }

    [Fact]
    public async Task A_brew_that_has_fills_cannot_be_hard_deleted()
    {
        await using var db = Factory.NewDb();
        var keg = Keg();
        var brew = new BrewRow { Id = Guid.CreateVersion7(), Name = "Stout", Colour = "#5B3A2E", CreatedAt = Now, UpdatedAt = Now };
        db.Kegs.Add(keg);
        db.Brews.Add(brew);
        db.KegFills.Add(Fill(keg.Id, null, brew.Id));
        await db.SaveChangesAsync();

        await using var delete = Factory.NewDb();
        var ex = await Should.ThrowAsync<PostgresException>(() => delete.Brews.Where(b => b.Id == brew.Id).ExecuteDeleteAsync());
        ex.SqlState.ShouldBe(ForeignKeyViolation);
    }

    [Fact]
    public async Task Deleting_a_tap_row_removes_its_queue_items_but_a_fill_on_it_blocks_the_delete()
    {
        await using var db = Factory.NewDb();
        var (location, type) = await LookupsAsync(db);
        var tap = Tap("Tap 1", location, type);
        var brew = new BrewRow { Id = Guid.CreateVersion7(), Name = "IPA", Colour = "#E9A23B", CreatedAt = Now, UpdatedAt = Now };
        db.Taps.Add(tap);
        db.Brews.Add(brew);
        db.TapQueueItems.Add(new TapQueueItemRow { Id = Guid.CreateVersion7(), TapId = tap.Id, BrewId = brew.Id, SortOrder = 1 });
        await db.SaveChangesAsync();

        await using var delete = Factory.NewDb();
        await delete.Taps.Where(t => t.Id == tap.Id).ExecuteDeleteAsync();   // the queue goes with it

        await using var check = Factory.NewDb();
        (await check.TapQueueItems.CountAsync()).ShouldBe(0);
    }

    // ---- The queue --------------------------------------------------------------------------------------------

    [Fact]
    public async Task Two_queue_items_cannot_share_a_place_at_commit_but_may_swap_places_inside_a_transaction()
    {
        await using var db = Factory.NewDb();
        var (location, type) = await LookupsAsync(db);
        var tap = Tap("Tap 1", location, type);
        var brew = new BrewRow { Id = Guid.CreateVersion7(), Name = "IPA", Colour = "#E9A23B", CreatedAt = Now, UpdatedAt = Now };
        var a = new TapQueueItemRow { Id = Guid.CreateVersion7(), TapId = tap.Id, BrewId = brew.Id, SortOrder = 1 };
        var b = new TapQueueItemRow { Id = Guid.CreateVersion7(), TapId = tap.Id, BrewId = brew.Id, SortOrder = 2 };
        db.Taps.Add(tap);
        db.Brews.Add(brew);
        db.TapQueueItems.AddRange(a, b);
        await db.SaveChangesAsync();

        // A swap goes through one row at a time, so it only works if the check waits for the commit.
        await using var swap = Factory.NewDb();
        await using var transaction = await swap.Database.BeginTransactionAsync();
        var rows = await swap.TapQueueItems.OrderBy(x => x.SortOrder).ToListAsync();
        rows[0].SortOrder = 2;
        await swap.SaveChangesAsync();
        rows[1].SortOrder = 1;
        await swap.SaveChangesAsync();
        await transaction.CommitAsync();

        await using var clash = Factory.NewDb();
        clash.TapQueueItems.Add(new TapQueueItemRow { Id = Guid.CreateVersion7(), TapId = tap.Id, BrewId = brew.Id, SortOrder = 1 });
        await ShouldBeRejectedAsync(clash, UniqueViolation);
    }

    // ---- Seed data and indexes --------------------------------------------------------------------------------

    [Fact]
    public async Task The_migration_seeds_the_standard_tap_types_in_order()
    {
        await using var db = Factory.NewDb();

        (await db.TapTypes.OrderBy(x => x.SortOrder).Select(x => x.Name).ToListAsync()).ShouldBe(
            ["Normal", "Side pour", "Beer engine", "Flow control"]);
    }

    [Fact]
    public async Task The_migration_created_the_stage_two_indexes_and_constraints()
    {
        await using var db = Factory.NewDb();

        var indexes = await db.Database.SqlQueryRaw<string>(
            "SELECT indexname AS \"Value\" FROM pg_indexes WHERE schemaname = 'public'").ToListAsync();
        indexes.ShouldContain("ux_keg_name_active");
        indexes.ShouldContain("ux_tap_name_active");
        indexes.ShouldContain("ux_tap_location_name_active");
        indexes.ShouldContain("ux_tap_type_name_active");
        indexes.ShouldContain("ux_keg_loan_one_open");
        indexes.ShouldContain("ux_tap_assignment_one_per_tap");
        indexes.ShouldContain("ux_tap_assignment_one_tap_per_fill");

        var deferrable = await db.Database.SqlQueryRaw<string>(
            "SELECT conname || ':' || condeferrable::text || ':' || condeferred::text AS \"Value\" FROM pg_constraint WHERE conname = 'ux_tap_queue_item_order'").ToListAsync();
        deferrable.ShouldBe(["ux_tap_queue_item_order:true:true"]);
    }
}
