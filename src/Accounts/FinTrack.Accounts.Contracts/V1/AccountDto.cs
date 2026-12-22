using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Accounts.Contracts.V1;

/// <summary>
/// One account (ARCHITECTURE 14.2), version 1 of the contract: where money physically is, with the balance last recorded for it as of
/// today. Within V1 the shape grows only by new properties at the end. Its JSON is the one Budget answered with before the move (plan 2
/// C22).
/// </summary>
/// <param name="Id">The account's ID (a GUID string in JSON).</param>
/// <param name="Name">The name, unique among the owner's active accounts without regard to case.</param>
/// <param name="Currency">Every balance of the account is in this currency; JSON: its code.</param>
/// <param name="Kind">A bank account, cash or another place.</param>
/// <param name="Status">Active or archived.</param>
/// <param name="LatestBalance">
/// The balance of the latest recorded balance dated on or before today in the owner's time zone (a reversed one does not count; of
/// several on one day, the one recorded last), zero or above, in <paramref name="Currency"/>; <c>null</c> when none is recorded yet, and
/// before the owner's settings exist (there is no "today" without them).
/// </param>
/// <param name="LatestBalanceOn">The day <paramref name="LatestBalance"/> was read (<c>yyyy-MM-dd</c>); <c>null</c> exactly when it is <c>null</c>.</param>
/// <param name="Purpose">Savings or spending (plan 2 C24); added in step 20, so an account created before it is <c>Savings</c>.</param>
public sealed record AccountDto(
    Guid Id,
    string Name,
    Currency Currency,
    AccountKind Kind,
    AccountStatus Status,
    Money? LatestBalance,
    DateOnly? LatestBalanceOn,
    AccountPurpose Purpose = AccountPurpose.Savings);
