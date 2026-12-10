using BrewTrack.Api;
using BrewTrack.Api.Persistence;
using BrewTrack.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Shouldly;

namespace BrewTrack.IntegrationTests;

[Collection(PostgresCollection.Name)]
public class DatabaseTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    [Fact]
    public async Task Migrations_applied_on_start_and_can_be_applied_again()
    {
        await using var db = Factory.NewDb();

        (await db.Database.GetPendingMigrationsAsync()).ShouldBeEmpty();
        (await db.Database.GetAppliedMigrationsAsync()).ShouldNotBeEmpty();

        await db.Database.MigrateAsync();   // running them again must be harmless

        (await db.Database.GetPendingMigrationsAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Tables_and_columns_are_singular_snake_case()
    {
        await using var db = Factory.NewDb();

        var tables = await db.Database
            .SqlQueryRaw<string>("select table_name as \"Value\" from information_schema.tables where table_schema = 'public'")
            .ToListAsync();
        tables.ShouldContain("setting");
        tables.ShouldContain("audit_log");

        var columns = await db.Database
            .SqlQueryRaw<string>("select column_name as \"Value\" from information_schema.columns where table_name = 'audit_log'")
            .ToListAsync();
        columns.ShouldBe(["id", "at", "command_id", "undo_of", "command", "entity_type", "entity_id", "action", "before", "after"],
            ignoreOrder: true);
    }

    [Fact]
    public async Task The_default_settings_are_seeded_on_first_start()
    {
        var settings = await GetJsonAsync("/api/settings");

        settings.EnumerateObject().Select(p => p.Name).Order().ShouldBe(
        [
            "calendar.default_duration_weeks", "calendar.default_range", "competition.boty_points",
            "competition.brew_lead_weeks", "competition.condition_lead_weeks", "notifications.lead_days", "planning.order_lead_weeks",
            "sync.interval_minutes", "time.zone", "ui.theme", "units.system",
        ]);
        settings.GetProperty("units.system").GetString().ShouldBe("metric");
        settings.GetProperty("time.zone").GetString().ShouldBe("UTC");
        settings.GetProperty("competition.boty_points").GetProperty("gold").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task Seeding_again_never_overwrites_a_changed_setting()
    {
        await ChangeSettingAsync("units.system", "imperial");

        await DatabaseInitializer.InitialiseAsync(Factory.Services, NullLogger.Instance);

        (await GetJsonAsync("/api/settings")).GetProperty("units.system").GetString().ShouldBe("imperial");
    }

    [Fact]
    public async Task The_database_rejects_an_audit_action_that_is_not_in_the_list()
    {
        await using var db = Factory.NewDb();

        var ex = await Should.ThrowAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(
            "insert into audit_log (at, command_id, command, entity_type, entity_id, action) " +
            "values (now(), gen_random_uuid(), 'X', 'thing', gen_random_uuid(), 'explode')"));

        ex.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task Settings_use_the_postgres_xmin_column_as_their_concurrency_token()
    {
        await using var db = Factory.NewDb();

        var xmin = await db.Database
            .SqlQueryRaw<string>("select xmin::text as \"Value\" from setting where key = 'ui.theme'")
            .SingleAsync();

        uint.Parse(xmin).ShouldBeGreaterThan(0u);
        var columns = await db.Database
            .SqlQueryRaw<string>("select column_name as \"Value\" from information_schema.columns where table_name = 'setting'")
            .ToListAsync();
        columns.ShouldBe(["key", "value", "updated_at"], ignoreOrder: true);   // xmin is a system column, not a real one
    }
}
