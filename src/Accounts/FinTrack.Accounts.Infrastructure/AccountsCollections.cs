namespace FinTrack.Accounts.Infrastructure;

/// <summary>
/// The Accounts context's own collections (ARCHITECTURE 2.2, 14.1). The ledger's collections (<c>accounts_ledger_heads</c>,
/// <c>accounts_outbox</c>, <c>accounts_processed_events</c>) are named by the shared ledger.
/// </summary>
public static class AccountsCollections
{
    /// <summary>The owner's accounts, archived ones included, in the shape of <c>budget_accounts</c> (plan 2 C22).</summary>
    public const string Accounts = "accounts_accounts";

    /// <summary>The owner's Accounts journal (<c>BalanceObserved</c>, <c>Reversal</c>), append-only, in the shapes of <c>budget_journal</c>.</summary>
    public const string Journal = "accounts_journal";
}
