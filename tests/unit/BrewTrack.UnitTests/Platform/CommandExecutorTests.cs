using BrewTrack.Api.Common;
using BrewTrack.Api.Platform.Commands;
using BrewTrack.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace BrewTrack.UnitTests.Platform;

public class CommandExecutorTests
{
    private readonly List<string> _log = [];
    private readonly FakeAuditStore _audit;
    private readonly FakeClock _clock = new();
    private readonly CommandExecutor _executor;

    public CommandExecutorTests()
    {
        _audit = new FakeAuditStore(_log);
        var services = new ServiceCollection();
        services.AddSingleton<ICommandHandler<TestCommand, string>>(new TestCommandHandler(_log));
        services.AddSingleton<IValidator<TestCommand>>(new TestCommandValidator(_log));
        _executor = new CommandExecutor(services.BuildServiceProvider(), new FakeUnitOfWork(_log), _audit, _clock);
    }

    [Fact]
    public async Task A_successful_command_runs_in_order_and_commits()
    {
        var result = await _executor.ExecuteAsync<TestCommand, string>(new TestCommand("new"));

        _log.ShouldBe(["exists-check", "validate", "begin", "handler", "audit", "commit"]);
        result.Data.ShouldBe("new");
        result.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_audit_row_carries_the_command_id_name_and_clock_time()
    {
        var id = Guid.NewGuid();

        var result = await _executor.ExecuteAsync<TestCommand, string>(new TestCommand("new"), id);

        result.CommandId.ShouldBe(id);
        var row = _audit.Rows.ShouldHaveSingleItem();
        row.CommandId.ShouldBe(id);
        row.Command.ShouldBe("Test");
        row.At.ShouldBe(_clock.UtcNow);
        row.UndoOf.ShouldBeNull();
    }

    [Fact]
    public async Task A_command_id_is_generated_when_none_is_given()
    {
        var result = await _executor.ExecuteAsync<TestCommand, string>(new TestCommand("new"));

        result.CommandId.ShouldNotBe(Guid.Empty);
        _audit.Rows.Single().CommandId.ShouldBe(result.CommandId);
    }

    [Fact]
    public async Task Failed_validation_writes_nothing_and_never_opens_a_transaction()
    {
        var ex = await Should.ThrowAsync<AppException>(() => _executor.ExecuteAsync<TestCommand, string>(new TestCommand("")));

        ex.Code.ShouldBe("VALIDATION_FAILED");
        ex.Status.ShouldBe(400);
        ex.Errors!["value"].ShouldBe(["Required."]);
        _log.ShouldBe(["exists-check", "validate"]);
        _audit.Rows.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_handler_failure_rolls_back_and_does_not_commit()
    {
        await Should.ThrowAsync<InvalidOperationException>(
            () => _executor.ExecuteAsync<TestCommand, string>(new TestCommand("new", Fail: true)));

        _log.ShouldContain("rollback");
        _log.ShouldNotContain("commit");
    }

    [Fact]
    public async Task Repeating_a_command_id_is_refused_and_applies_nothing_twice()
    {
        var id = Guid.NewGuid();
        await _executor.ExecuteAsync<TestCommand, string>(new TestCommand("new"), id);
        _log.Clear();

        var ex = await Should.ThrowAsync<AppException>(() => _executor.ExecuteAsync<TestCommand, string>(new TestCommand("new"), id));

        ex.Code.ShouldBe("COMMAND_ALREADY_APPLIED");
        ex.Status.ShouldBe(409);
        _log.ShouldBe(["exists-check"]);
    }

    [Fact]
    public async Task Warnings_raised_by_the_handler_come_back_in_the_envelope()
    {
        var result = await _executor.ExecuteAsync<TestCommand, string>(new TestCommand("new", Warn: true));

        result.Warnings.ShouldHaveSingleItem().Code.ShouldBe("TEST_WARNING");
    }

    [Fact]
    public async Task A_command_without_a_registered_handler_is_a_programming_error()
    {
        var executor = new CommandExecutor(new ServiceCollection().BuildServiceProvider(),
            new FakeUnitOfWork(_log), _audit, _clock);

        await Should.ThrowAsync<InvalidOperationException>(
            () => executor.ExecuteAsync<TestCommand, string>(new TestCommand("new")));
    }

    [Fact]
    public void The_command_name_drops_the_Command_suffix()
    {
        CommandExecutor.NameOf<TestCommand>().ShouldBe("Test");
    }
}
