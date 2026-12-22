namespace FinTrack.Budget.Contracts.V1.Buckets;

/// <summary>
/// Body of <c>POST /api/v1/buckets/{id}/home-accounts</c> (plan 2 C24). Answers 204; an empty list clears the set and the same set, in any
/// order, changes nothing. Fails, in this order, with <c>bucket.not_found</c> (404), <c>bucket.archived</c>,
/// <c>bucket.home_accounts_not_allowed</c> (an investment bucket; 422), <c>validation.failed</c> (rule <c>DistinctAccounts</c> or
/// <c>MaxAccounts</c> at <c>accountIds</c>), and then, for each account in the order given, <c>account.not_found</c> (404),
/// <c>account.archived</c> or <c>account.currency_mismatch</c> (422).
/// </summary>
/// <param name="AccountIds">The accounts where the bucket's money is: at most 10, each once, active, in the bucket's currency.</param>
public sealed record SetBucketHomeAccountsRequest(IReadOnlyList<Guid> AccountIds);
