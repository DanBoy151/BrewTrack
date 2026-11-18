using BrewTrack.Api.Common;

namespace BrewTrack.Api.Platform.Commands;

/// <summary>
/// The command pipeline (API Outline, section 10): reject a repeated command id, validate, open the
/// transaction, run the handler, commit. A failure at any point rolls the whole command back, audit rows included.
/// </summary>
public sealed class CommandExecutor(
    IServiceProvider services,
    IUnitOfWork unitOfWork,
    IAuditStore auditStore,
    IClock clock)
{
    public async Task<CommandEnvelope<TResult>> ExecuteAsync<TCommand, TResult>(
        TCommand command, Guid? commandId = null, CancellationToken cancellationToken = default)
        where TCommand : ICommand<TResult>
    {
        var id = commandId ?? Guid.CreateVersion7();

        if (await auditStore.CommandExistsAsync(id, cancellationToken))
        {
            throw AppException.Conflict("COMMAND_ALREADY_APPLIED", "Command already applied",
                "This command id has already been used, so the edit was not applied twice.");
        }

        var validator = services.GetService(typeof(IValidator<TCommand>)) as IValidator<TCommand>;
        if (validator is not null)
        {
            var errors = validator.Validate(command);
            if (errors.Count > 0) throw AppException.Validation(errors);
        }

        var handler = (ICommandHandler<TCommand, TResult>?)services.GetService(typeof(ICommandHandler<TCommand, TResult>))
            ?? throw new InvalidOperationException($"No handler is registered for {typeof(TCommand).Name}.");

        var scope = new CommandScope(id, NameOf<TCommand>(), clock.UtcNow, auditStore);

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var data = await handler.HandleAsync(command, scope, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            return new CommandEnvelope<TResult>(id, data, scope.Warnings);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    /// <summary>MoveBrewCommand becomes MoveBrew. Used as the readable command name in the audit log.</summary>
    public static string NameOf<TCommand>()
    {
        var name = typeof(TCommand).Name;
        return name.EndsWith("Command", StringComparison.Ordinal) ? name[..^"Command".Length] : name;
    }
}
