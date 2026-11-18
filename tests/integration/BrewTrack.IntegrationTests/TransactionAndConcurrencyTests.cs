using BrewTrack.Api.Common;
using BrewTrack.Api.Persistence;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace BrewTrack.IntegrationTests;

public sealed record FailAfterWritingCommand : ICommand<string>;

/// <summary>Flushes a change and its audit row to the database, then fails. Everything must disappear.</summary>
public sealed class FailAfterWritingHandler(BrewTrackDb db) : ICommandHandler<FailAfterWritingCommand, string>
{
    public async Task<string> HandleAsync(FailAfterWritingCommand command, CommandScope scope, CancellationToken cancellationToken)
    {
        var row = await db.Settings.FirstAsync(x => x.Key == "ui.theme", cancellationToken);
        row.Value = "\"dark\"";
        scope.Record("setting", Guid.NewGuid(), AuditActions.Update, null, null);
        await db.SaveChangesAsync(cancellationToken);   // already in the database, inside the transaction
        throw new InvalidOperationException("boom");
    }
}

[Collection(PostgresCollection.Name)]
public class TransactionAndConcurrencyTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    [Fact]
    public async Task The_audit_row_is_written_in_the_same_transaction_as_the_change_and_rolls_back_with_it()
    {
        using var factory = Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<ICommandHandler<FailAfterWritingCommand, string>, FailAfterWritingHandler>()));
        using var scope = factory.Services.CreateScope();
        var executor = scope.ServiceProvider.GetRequiredService<CommandExecutor>();

        await Should.ThrowAsync<InvalidOperationException>(
            () => executor.ExecuteAsync<FailAfterWritingCommand, string>(new FailAfterWritingCommand()));

        await using var db = Factory.NewDb();
        (await db.Settings.SingleAsync(x => x.Key == "ui.theme")).Value.ShouldBe("\"system\"");
        (await db.AuditLog.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task A_successful_command_commits_the_change_and_its_audit_row_together()
    {
        await ChangeSettingAsync("ui.theme", "dark");

        await using var db = Factory.NewDb();
        (await db.Settings.SingleAsync(x => x.Key == "ui.theme")).Value.ShouldBe("\"dark\"");
        (await db.AuditLog.SingleAsync()).EntityType.ShouldBe("setting");
    }

    [Fact]
    public async Task A_stale_write_is_caught_by_the_xmin_token_and_mapped_to_the_documented_409()
    {
        await using var first = Factory.NewDb();
        await using var second = Factory.NewDb();
        var a = await first.Settings.SingleAsync(x => x.Key == "ui.theme");
        var b = await second.Settings.SingleAsync(x => x.Key == "ui.theme");
        var versionBefore = a.Version;

        b.Value = "\"dark\"";
        await second.SaveChangesAsync();   // someone else saves first

        a.Value = "\"light\"";
        var ex = await Should.ThrowAsync<DbUpdateConcurrencyException>(() => first.SaveChangesAsync());

        await using var check = Factory.NewDb();
        var stored = await check.Settings.SingleAsync(x => x.Key == "ui.theme");
        stored.Value.ShouldBe("\"dark\"");
        stored.Version.ShouldNotBe(versionBefore);

        var problem = ProblemExceptionHandler.Map(ex, new DefaultHttpContext(), NullLogger.Instance);
        problem.Status.ShouldBe(409);
        problem.Extensions["code"].ShouldBe("CONCURRENCY_CONFLICT");
    }
}
