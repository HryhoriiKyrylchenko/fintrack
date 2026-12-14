using FinTrack.Shared.Kernel.Monetary;
using FluentResults;
using Mediator;

namespace FinTrack.Accounts.Contracts.V1;

/// <summary>
/// The balances recorded for one account (ARCHITECTURE 14.2, plan 2 C22), newest first in the replay order (by the day read, then the time
/// recorded), reversed ones included with the reversal that cancelled them; reversals themselves are not rows. Fails with
/// <c>account.not_found</c> (404) for an account the owner does not have. <c>GET /api/v1/accounts/{id}/balances</c>.
/// </summary>
/// <param name="AccountId">The account, archived ones included.</param>
public sealed record GetAccountBalanceHistory(Guid AccountId) : IQuery<Result<IReadOnlyList<BalanceObservationDto>>>;

/// <summary>One recorded balance of an account, version 1 of the contract. Within V1 the shape grows only by new properties at the end.</summary>
/// <param name="Id">The entry's ID (a GUID string in JSON); the ID a reversal names.</param>
/// <param name="ObservedOn">The day the balance was read (<c>yyyy-MM-dd</c>), never after the day it was recorded.</param>
/// <param name="Balance">What the account held that day, zero or above, in the account's currency.</param>
/// <param name="RecordedAt">When the system recorded it (UTC). Balances recorded together share it.</param>
/// <param name="Note">The note, or <c>null</c>.</param>
/// <param name="Tags">The tags, possibly none.</param>
/// <param name="GroupId">The balances recorded in one sitting with several accounts share it; <c>null</c> for one recorded alone.</param>
/// <param name="Source">Where it came from: <c>Manual</c>, <c>Import:&lt;connector&gt;</c> or <c>Agent:&lt;name&gt;</c>.</param>
/// <param name="ExternalId">The source's own ID of an imported balance, or <c>null</c> (always in phase 2).</param>
/// <param name="ReversedBy">The reversal that cancelled it, which then counts as never recorded; <c>null</c> while it counts.</param>
public sealed record BalanceObservationDto(
    Guid Id,
    DateOnly ObservedOn,
    Money Balance,
    DateTimeOffset RecordedAt,
    string? Note,
    IReadOnlyList<string> Tags,
    Guid? GroupId,
    string Source,
    string? ExternalId,
    Guid? ReversedBy);
