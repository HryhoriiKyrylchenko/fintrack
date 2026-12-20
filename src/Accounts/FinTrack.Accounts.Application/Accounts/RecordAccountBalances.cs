using FinTrack.Accounts.Application.Journal;
using FinTrack.Accounts.Domain;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FluentResults;
using FluentValidation;
using Mediator;

namespace FinTrack.Accounts.Application.Accounts;

/// <summary>
/// Records the balances of one or more accounts as read on one day (<c>POST /api/v1/accounts/balances</c>, ARCHITECTURE 14.2, plan 2 C2):
/// one <see cref="BalanceObserved"/> per line, in the order of the lines, all in one commit through <see cref="AccountsJournalWriter"/>
/// and, with several lines, under <paramref name="GroupId"/> (B15). A repeat must match the whole group (otherwise
/// <see cref="AccountsErrorCodes.EntryIdReused"/>, 409). For each line: <see cref="AccountsErrorCodes.AccountNotFound"/> (404) when the
/// owner has no such account, then (after the repeat) <see cref="AccountsErrorCodes.AccountArchived"/> (422); then the entries' own rules
/// (<see cref="AccountsErrorCodes.AccountCurrencyMismatch"/>, <see cref="AccountsErrorCodes.EntryDateInFuture"/>).
/// </summary>
/// <param name="GroupId">The group of the entries, a version 7 UUID from the client: required with several lines, optional with one.</param>
/// <param name="OccurredOn">The day the balances were read.</param>
/// <param name="Note">An optional note, copied to every entry.</param>
/// <param name="Tags">Tags, possibly none, copied to every entry.</param>
/// <param name="Lines">One line per account, in order.</param>
public sealed record RecordAccountBalances(
    Guid? GroupId,
    DateOnly OccurredOn,
    string? Note,
    IReadOnlyList<string> Tags,
    IReadOnlyList<AccountBalanceLine> Lines) : ICommand<Result>, ILedgerCommand;

/// <summary>One account's balance in <see cref="RecordAccountBalances"/>.</summary>
/// <param name="Id">The entry's ID, a version 7 UUID from the client.</param>
/// <param name="AccountId">The account.</param>
/// <param name="Balance">What the account held, zero or above, in its currency.</param>
public sealed record AccountBalanceLine(Guid Id, Guid AccountId, Money Balance);

/// <summary>
/// Shape checks: at least one line; every ID of the command different (rule <see cref="DistinctIds"/> at <c>lines</c>); each account once
/// (rule <see cref="DistinctAccounts"/> at <c>lines</c>: which of two balances of one account counts would depend on the entries' IDs
/// within one commit); a group ID with several lines; each line with an ID, an account and a balance not below zero (rule
/// <see cref="BalanceObserved.NotNegative"/>); note and tags.
/// </summary>
public sealed class RecordAccountBalancesValidator : AbstractValidator<RecordAccountBalances>
{
    /// <summary>The <c>rule</c> of IDs of one command that are not all different, at <c>lines</c> (the code Budget answered with).</summary>
    public const string DistinctIds = "DistinctIds";

    /// <summary>The <c>rule</c> of one account named on two lines, at <c>lines</c>.</summary>
    public const string DistinctAccounts = "DistinctAccounts";

    /// <summary>Creates the rules.</summary>
    public RecordAccountBalancesValidator()
    {
        RuleFor(command => command.GroupId).NotEqual(Guid.Empty);
        RuleFor(command => command.GroupId).NotNull().When(command => command.Lines is { Count: > 1 });
        RuleFor(command => command.Lines).NotEmpty()
            .Must((command, lines) => lines is null || lines.Any(line => line is null) || HaveDistinctIds(command)).WithErrorCode(DistinctIds)
            .Must(lines => lines is null || lines.Any(line => line is null) || lines.Select(line => line.AccountId).Distinct().Count() == lines.Count)
            .WithErrorCode(DistinctAccounts);
        RuleForEach(command => command.Lines).NotNull().ChildRules(line =>
        {
            line.RuleFor(value => value.Id).NotEmpty();
            line.RuleFor(value => value.AccountId).NotEmpty();
            line.RuleFor(value => value.Balance).NotNull()
                .Must(balance => balance is null || balance.Amount >= 0m).WithErrorCode(BalanceObserved.NotNegative);
        });
        RuleFor(command => command.Note).EntryNote();
        RuleFor(command => command.Tags).EntryTags();
        RuleForEach(command => command.Tags).EntryTag();
    }

    // The group's and the lines' IDs: all different.
    private static bool HaveDistinctIds(RecordAccountBalances command)
    {
        List<Guid> ids = [.. command.Lines.Select(line => line.Id), .. command.GroupId is { } group ? [group] : Array.Empty<Guid>()];
        return ids.Distinct().Count() == ids.Count;
    }
}

/// <summary>Builds one <see cref="BalanceObserved"/> per line and writes them through <see cref="AccountsJournalWriter"/>.</summary>
public sealed class RecordAccountBalancesHandler(AccountsJournalWriter writer) : ICommandHandler<RecordAccountBalances, Result>
{
    /// <inheritdoc />
    public ValueTask<Result> Handle(RecordAccountBalances command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        return writer.WriteAsync(
            [.. command.Lines.Select(line => line.Id)],
            command.GroupId,
            context =>
            {
                var info = new EntryInfo(command.Note, command.Tags, EntrySource.Manual, context.GroupId);
                var entries = new List<Result<AccountsJournalEntry>>();
                var rules = new List<Result>();
                for (var index = 0; index < command.Lines.Count; index++)
                {
                    var line = command.Lines[index];
                    if (context.State.FindAccount(line.AccountId) is not { } account)
                    {
                        return Result.Fail<AccountsDraft>(AppError.NotFound(AccountsErrorCodes.AccountNotFound));
                    }

                    entries.Add(BalanceObserved.Create(context.EntryIds[index], context.Owner, account, line.Balance, command.OccurredOn, context.Today, info, context.Now)
                        .Map(entry => (AccountsJournalEntry)entry));
                    rules.Add(CheckAccount(account));
                }

                // The first line's failure, in the order of the lines.
                var failed = rules.Find(rule => rule.IsFailed);
                return Result.Ok(new AccountsDraft(entries, failed ?? Result.Ok()));
            },
            cancellationToken);
    }

    // An archived account takes no new balance, so its balance stays as it was when it was archived (zero or none).
    private static Result CheckAccount(Account account) =>
        account.Status == AccountStatus.Archived
            ? Result.Fail(AppError.BusinessRule(AccountsErrorCodes.AccountArchived))
            : Result.Ok();
}
