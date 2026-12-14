using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Kernel.Journal;

namespace FinTrack.Accounts.Application;

/// <summary>
/// Reads the Accounts context's stored documents for the current owner. Implemented in Accounts.Infrastructure on the owner-scoped
/// collections; writes never go through here, only through <c>ILedger</c>. Use it only through <see cref="AccountsStateLoader"/>, which
/// reads the ledger version first.
/// </summary>
public interface IAccountsStore
{
    /// <summary>All of the owner's accounts, archived ones included, in no particular order.</summary>
    Task<IReadOnlyList<Account>> GetAccountsAsync(CancellationToken cancellationToken);

    /// <summary>The owner's whole Accounts journal, in replay order (<see cref="ReplayOrder"/>).</summary>
    Task<IReadOnlyList<AccountsJournalEntry>> GetJournalAsync(CancellationToken cancellationToken);
}
