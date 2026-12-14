using FinTrack.Budget.Domain.Accounts;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Settings;
using FinTrack.Shared.Kernel.Journal;

namespace FinTrack.Budget.Application;

/// <summary>
/// Reads Budget's stored documents for the current owner. Implemented in Budget.Infrastructure on
/// the owner-scoped collections; writes never go through here, only through <c>ILedger</c>.
/// Use it only through <see cref="BudgetStateLoader"/>, which reads the ledger version first.
/// </summary>
public interface IBudgetStore
{
    /// <summary>The owner's settings, or <c>null</c> before they are saved for the first time.</summary>
    Task<OwnerSettings?> GetSettingsAsync(CancellationToken cancellationToken);

    /// <summary>All of the owner's buckets, archived ones included, in no particular order.</summary>
    Task<IReadOnlyList<Bucket>> GetBucketsAsync(CancellationToken cancellationToken);

    /// <summary>All of the owner's accounts, archived ones included, in no particular order (plan 2 C2).</summary>
    Task<IReadOnlyList<Account>> GetAccountsAsync(CancellationToken cancellationToken);

    /// <summary>The owner's whole journal, in replay order (<see cref="ReplayOrder"/>).</summary>
    Task<IReadOnlyList<JournalEntry>> GetJournalAsync(CancellationToken cancellationToken);
}
