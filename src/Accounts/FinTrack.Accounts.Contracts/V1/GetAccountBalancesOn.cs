using FinTrack.Shared.Kernel.Monetary;
using FluentResults;
using Mediator;

namespace FinTrack.Accounts.Contracts.V1;

/// <summary>
/// Every account of the owner, archived ones included, as created (oldest first), each with its balance on <paramref name="AsOf"/>: the
/// latest recorded balance dated on or before that day, as known today (a reversal counts whatever its own date). For another context
/// (Budget's reconciliation, plan 2 C22) and later agents; it has no route. It needs no owner settings: the day is the caller's, who
/// refuses a day after today itself.
/// </summary>
/// <param name="AsOf">The day.</param>
public sealed record GetAccountBalancesOn(DateOnly AsOf) : IQuery<Result<IReadOnlyList<AccountBalanceOnDto>>>;

/// <summary>One account and its balance on a day, version 1 of the contract. Within V1 the shape grows only by new properties at the end.</summary>
/// <param name="AccountId">The account's ID (a GUID string in JSON).</param>
/// <param name="Name">The account's name today.</param>
/// <param name="Currency">The account's currency; JSON: its code.</param>
/// <param name="Kind">A bank account, cash or another place.</param>
/// <param name="Status">Active or archived, today (not on the day asked).</param>
/// <param name="Balance">The balance on the day, zero or above, in <paramref name="Currency"/>; <c>null</c> when none was recorded on or before it.</param>
/// <param name="ObservedOn">The day that balance was read (<c>yyyy-MM-dd</c>), on or before the day asked; <c>null</c> exactly when <paramref name="Balance"/> is.</param>
/// <param name="Purpose">Savings or spending, today (not on the day asked; plan 2 C24).</param>
public sealed record AccountBalanceOnDto(
    Guid AccountId,
    string Name,
    Currency Currency,
    AccountKind Kind,
    AccountStatus Status,
    Money? Balance,
    DateOnly? ObservedOn,
    AccountPurpose Purpose = AccountPurpose.Savings);
