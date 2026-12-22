using FinTrack.Accounts.Contracts.V1;
using FinTrack.Budget.Domain;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Results;
using FluentResults;
using FluentValidation;
using Mediator;

namespace FinTrack.Budget.Application.Buckets;

/// <summary>
/// Sets the home accounts of a bucket, the accounts where its money is (<c>POST /api/v1/buckets/{id}/home-accounts</c>, plan 2 C24). A
/// document edit under Budget's ledger version, like a rename: it changes no replayed figure, so it has no history. An empty list clears
/// the set; the same set (in any order) succeeds and writes nothing. Fails, in this order, with <see cref="BudgetErrorCodes.BucketNotFound"/>
/// (404), <see cref="BudgetErrorCodes.BucketArchived"/>, <see cref="BudgetErrorCodes.BucketHomeAccountsNotAllowed"/> (an investment
/// bucket), <c>validation.failed</c> (rule <see cref="HomeAccountsRules.DistinctAccounts"/> or <see cref="HomeAccountsRules.MaxAccounts"/>
/// at <c>accountIds</c>), and then, for each account in the order given, <see cref="BudgetErrorCodes.AccountNotFound"/> (404),
/// <see cref="BudgetErrorCodes.AccountArchived"/> and <see cref="BudgetErrorCodes.AccountCurrencyMismatch"/> (422).
/// </summary>
/// <param name="Id">The bucket's ID.</param>
/// <param name="AccountIds">The accounts, at most <see cref="HomeAccountsRules.MaxAccounts"/>, each once.</param>
public sealed record SetBucketHomeAccounts(Guid Id, IReadOnlyList<Guid> AccountIds) : ICommand<Result>, ILedgerCommand;

/// <summary>The names of the rules checked by <see cref="SetBucketHomeAccountsHandler"/>, and the limit.</summary>
public static class HomeAccountsRules
{
    /// <summary>The most home accounts one bucket has.</summary>
    public const int MaxAccountCount = 10;

    /// <summary>Rule name: an account is named twice.</summary>
    public const string DistinctAccounts = "DistinctAccounts";

    /// <summary>Rule name: more than <see cref="MaxAccountCount"/> accounts.</summary>
    public const string MaxAccounts = "MaxAccounts";
}

/// <summary>
/// Shape check: the list is there. The other rules about the list come after the bucket's own checks, so the handler makes them (the
/// order of C24 is part of the contract).
/// </summary>
public sealed class SetBucketHomeAccountsValidator : AbstractValidator<SetBucketHomeAccounts>
{
    /// <summary>Creates the rules.</summary>
    public SetBucketHomeAccountsValidator() => RuleFor(command => command.AccountIds).NotNull();
}

/// <summary>
/// Reads the state (version first), then the accounts through <see cref="GetAccounts"/> (never Accounts' collections, rule 3), checks in the
/// documented order and commits the bucket under the version it read.
/// </summary>
public sealed class SetBucketHomeAccountsHandler(BudgetStateLoader loader, ILedger ledger, ISender sender) : ICommandHandler<SetBucketHomeAccounts, Result>
{
    /// <inheritdoc />
    public async ValueTask<Result> Handle(SetBucketHomeAccounts command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var loaded = await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailed)
        {
            return loaded.ToResult();
        }

        var state = loaded.Value;
        if (state.FindBucket(command.Id) is not { } bucket)
        {
            return Result.Fail(AppError.NotFound(BudgetErrorCodes.BucketNotFound));
        }

        var allowed = bucket.EnsureCanHaveHomeAccounts();
        if (allowed.IsFailed)
        {
            return allowed;
        }

        if (command.AccountIds.Count > HomeAccountsRules.MaxAccountCount)
        {
            return Invalid(HomeAccountsRules.MaxAccounts);
        }

        if (command.AccountIds.Distinct().Count() != command.AccountIds.Count)
        {
            return Invalid(HomeAccountsRules.DistinctAccounts);
        }

        if (command.AccountIds.Count > 0)
        {
            var accounts = await sender.Send(new GetAccounts(IncludeArchived: true), cancellationToken).ConfigureAwait(false);
            if (accounts.IsFailed)
            {
                return accounts.ToResult();
            }

            foreach (var accountId in command.AccountIds)
            {
                var account = accounts.Value.FirstOrDefault(candidate => candidate.Id == accountId);
                if (account is null)
                {
                    return Result.Fail(AppError.NotFound(BudgetErrorCodes.AccountNotFound));
                }

                if (account.Status == AccountStatus.Archived)
                {
                    return Result.Fail(AppError.BusinessRule(BudgetErrorCodes.AccountArchived));
                }

                if (account.Currency != bucket.Currency)
                {
                    return Result.Fail(AppError.BusinessRule(BudgetErrorCodes.AccountCurrencyMismatch));
                }
            }
        }

        var changed = bucket.WithHomeAccounts(command.AccountIds);
        if (ReferenceEquals(changed, bucket))
        {
            return Result.Ok();
        }

        var committed = await ledger.CommitAsync(new LedgerCommit(BudgetLedger.Name, state.Version, saves: [changed]), cancellationToken)
            .ConfigureAwait(false);
        return committed.ToResult();
    }

    private static Result Invalid(string rule) =>
        Result.Fail(AppError.Validation(ErrorCodes.ValidationFailed, ("field", "accountIds"), ("rule", rule)));
}
