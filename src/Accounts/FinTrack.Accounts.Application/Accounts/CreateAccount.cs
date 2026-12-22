using FinTrack.Accounts.Contracts.V1;
using FinTrack.Accounts.Domain;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Shared.Kernel.Results;
using FluentResults;
using FluentValidation;
using Mediator;
using Account = FinTrack.Accounts.Domain.Accounts.Account;
using AccountId = FinTrack.Accounts.Domain.Accounts.AccountId;

namespace FinTrack.Accounts.Application.Accounts;

/// <summary>
/// Creates an account (<c>POST /api/v1/accounts</c>, ARCHITECTURE 14.2, plan 2 C2). The client generates <paramref name="Id"/>; a repeat
/// with the same ID and the same name (exact), currency, kind and purpose succeeds and writes nothing, with other values it fails with
/// <see cref="AccountsErrorCodes.AccountIdReused"/> (409, invariant 13). Fails with <c>id.invalid</c> (400) and
/// <see cref="AccountsErrorCodes.AccountNameTaken"/> (422). Needs no owner settings.
/// </summary>
/// <param name="Id">The new account's ID, a version 7 UUID from the client.</param>
/// <param name="Name">The name (the rules of <see cref="AccountNameRules"/>).</param>
/// <param name="Currency">The account's currency.</param>
/// <param name="Kind">A bank account, cash or another place.</param>
/// <param name="Purpose">Savings (the default) or spending (plan 2 C24); part of what a repeat must match.</param>
public sealed record CreateAccount(Guid Id, string Name, Currency Currency, AccountKind Kind, AccountPurpose Purpose = AccountPurpose.Savings) : ICommand<Result>, ILedgerCommand;

/// <summary>Shape checks. Whether the name is free is a domain rule (<see cref="Account.Create"/>).</summary>
public sealed class CreateAccountValidator : AbstractValidator<CreateAccount>
{
    /// <summary>Creates the rules.</summary>
    public CreateAccountValidator()
    {
        RuleFor(command => command.Name).AccountName();
        RuleFor(command => command.Currency).NotNull();
        RuleFor(command => command.Kind).IsInEnum();
        RuleFor(command => command.Purpose).IsInEnum();
    }
}

/// <summary>Reads the state (version first), recognises a repeat, creates the account and commits it under the version it read.</summary>
public sealed class CreateAccountHandler(AccountsStateLoader loader, ILedger ledger, IOwnerContext owner) : ICommandHandler<CreateAccount, Result>
{
    /// <inheritdoc />
    public async ValueTask<Result> Handle(CreateAccount command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var id = StronglyTypedId.FromClient<AccountId>(command.Id);
        if (id.IsFailed)
        {
            return id.ToResult();
        }

        var kind = AccountContractMapping.ToDomain(command.Kind);
        var purpose = AccountContractMapping.ToDomain(command.Purpose);
        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult();
        }

        var state = loaded.Value;
        if (state.FindAccount(command.Id) is { } existing)
        {
            return existing.HasDefinition(command.Name, command.Currency, kind, purpose)
                ? Result.Ok()
                : Result.Fail(AppError.Conflict(AccountsErrorCodes.AccountIdReused));
        }

        var account = Account.Create(id.Value, owner.OwnerId, command.Name, command.Currency, kind, state.Accounts, purpose);
        if (account.IsFailed)
        {
            return account.ToResult();
        }

        var committed = await ledger.CommitAsync(new LedgerCommit(AccountsLedger.Name, state.Version, saves: [account.Value]), cancellationToken)
            .ConfigureAwait(false);
        return committed.ToResult();
    }
}
