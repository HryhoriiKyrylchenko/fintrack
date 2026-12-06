using FinTrack.Budget.Application.Buckets;
using FinTrack.Budget.Domain;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Results;
using FluentResults;
using FluentValidation;
using Mediator;

namespace FinTrack.Budget.Application.Accounts;

/// <summary>
/// Renames an account (<c>POST /api/v1/accounts/{id}/rename</c>). Renaming to the current name succeeds and writes nothing; a change of
/// case only is a rename. Fails with <see cref="BudgetErrorCodes.AccountNotFound"/> (404), <see cref="BudgetErrorCodes.AccountArchived"/>
/// or <see cref="BudgetErrorCodes.AccountNameTaken"/> (422).
/// </summary>
/// <param name="Id">The account's ID.</param>
/// <param name="Name">The new name (the rules of <see cref="BucketNameRules"/>).</param>
public sealed record RenameAccount(Guid Id, string Name) : ICommand<Result>, ILedgerCommand;

/// <summary>Shape checks; which accounts may be renamed is the domain's rule.</summary>
public sealed class RenameAccountValidator : AbstractValidator<RenameAccount>
{
    /// <summary>Creates the rules.</summary>
    public RenameAccountValidator() => RuleFor(command => command.Name).BucketName();
}

/// <summary>Reads the state (version first), renames the account and commits it under the version it read.</summary>
public sealed class RenameAccountHandler(BudgetStateLoader loader, ILedger ledger) : ICommandHandler<RenameAccount, Result>
{
    /// <inheritdoc />
    public async ValueTask<Result> Handle(RenameAccount command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult();
        }

        var state = loaded.Value;
        if (state.FindAccount(command.Id) is not { } account)
        {
            return Result.Fail(AppError.NotFound(BudgetErrorCodes.AccountNotFound));
        }

        if (string.Equals(account.Name, command.Name, StringComparison.Ordinal))
        {
            return Result.Ok();
        }

        var renamed = account.Rename(command.Name, state.Accounts);
        if (renamed.IsFailed)
        {
            return renamed.ToResult();
        }

        var committed = await ledger.CommitAsync(new LedgerCommit(BudgetLedger.Name, state.Version, saves: [renamed.Value]), cancellationToken)
            .ConfigureAwait(false);
        return committed.ToResult();
    }
}
