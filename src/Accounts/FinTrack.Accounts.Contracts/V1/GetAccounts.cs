using FluentResults;
using Mediator;

namespace FinTrack.Accounts.Contracts.V1;

/// <summary>
/// The owner's accounts, as created (oldest first), each with its latest balance as of today. Archived accounts are left out unless
/// <paramref name="IncludeArchived"/> is set. <c>GET /api/v1/accounts[?includeArchived=true]</c>.
/// </summary>
/// <param name="IncludeArchived">Whether archived accounts are listed too.</param>
public sealed record GetAccounts(bool IncludeArchived = false) : IQuery<Result<IReadOnlyList<AccountDto>>>;
