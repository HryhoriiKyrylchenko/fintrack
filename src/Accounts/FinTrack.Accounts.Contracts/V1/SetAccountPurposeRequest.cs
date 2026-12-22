namespace FinTrack.Accounts.Contracts.V1;

/// <summary>
/// Body of <c>POST /api/v1/accounts/{id}/purpose</c> (plan 2 C24). Answers 204; setting the current purpose changes nothing. Fails with
/// <c>account.not_found</c> (404) or <c>account.archived</c> (422).
/// </summary>
/// <param name="Purpose">Savings or spending.</param>
public sealed record SetAccountPurposeRequest(AccountPurpose Purpose);
