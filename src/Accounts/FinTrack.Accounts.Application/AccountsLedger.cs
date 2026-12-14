using FinTrack.Shared.Kernel.Ledger;

namespace FinTrack.Accounts.Application;

/// <summary>The Accounts ledger: every Accounts write is committed under its version, and its collections start with <c>accounts_</c>.</summary>
public static class AccountsLedger
{
    /// <summary>The ledger name, <c>accounts</c>.</summary>
    public static readonly LedgerName Name = LedgerName.From("accounts");
}
